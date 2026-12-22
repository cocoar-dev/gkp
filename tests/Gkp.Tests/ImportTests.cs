using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Gkp.Platform.Api;
using Gkp.Platform.Importing;

namespace Gkp.Tests;

public sealed class ImportTests(Platform platform) : DeliveryTests(platform)
{
    private const string Later = "2026-02-01.0";

    private static Delivered[] Many(Region region, int count, string prefix = "m") =>
        [.. Enumerable.Range(0, count).Select(i => new Delivered($"{region.Name}-{prefix}{i}", Claims(region, $"Sample {prefix} {i * 7919}", i * 40)))];

    [Fact]
    public async Task A_pub_is_told_from_a_bar_and_found_by_its_kind()
    {
        var region = NewRegion();
        Delivered Place(int nr, string name, params string[] kinds) =>
            new($"{region.Name}-{nr}", new { name, position = region.Point(nr * 200), source_category = new[] { "food_and_drink" }.Concat(kinds) });
        await Import(region,
        [
            Place(1, "Zum Anker", "alcoholic_beverage_venue", "bar", "pub", "irish_pub"),
            Place(2, "Krone und Kanne", "casual_eatery", "gastropub"),
            Place(3, "Luna", "alcoholic_beverage_venue", "bar", "cocktail_bar"),
        ]);
        await Import(region, [new($"{region.Name}-osm", new { name = "Alter Krug", position = region.Point(900), source_category = new[] { "amenity", "amenity=pub" } })], source: "osm");
        async Task<IEnumerable<string>> Names(string question) =>
            (await Get<SearchAnswer>($"places?{question}&bbox={string.Join(',', region.Area)}")).Items.Select(p => p.Name).Order();
        foreach (var question in new[] { "q=pub", "q=kneipe", "category=pub" })
        {
            Assert.Equal(["Alter Krug", "Krone und Kanne", "Zum Anker"], await Names(question));
        }

        Assert.Equal(["Luna"], await Names("q=bar"));
    }

    [Fact]
    public async Task Sealing_checks_every_value_and_publishes_nothing()
    {
        var region = NewRegion();
        var revision = await Platform.Scalar<long>("select max(id) from catalog.revision");
        var delivery = await Deliver(region,
        [
            new($"{region.Name}-good", new
            {
                name = " Good ", position = region.Point(0), source_category = new[] { "food_and_drink", "casual_eatery", "cafe" },
                source_wikidata = "Q42", source_wikipedia = new[] { 1 },
                website = "ftp://files.example", phone = "+43 1 5550100", email = (string?)null, address = new { street = "Ring 1", country = "at" },
                opening_hours = new { weekly = new[] { new { days = new[] { "mo" }, intervals = new[] { new { from = "9", until = "18:00" } } } } },
            }),
            new($"{region.Name}-fallback", Claims(region, "Known by its parent", category: "museum_of_something_new")),
            new($"{region.Name}-strange", new { name = "Strange", position = region.Point(9), source_category = new[] { "quantum_shrine" } }, 7f),
            new($"{region.Name}-plain", new { name = "Plain", position = region.Point(20_000), colour = "red" }),
            new($"{region.Name}-nameless", new { name = " ", position = region.Point(0) }),
            new($"{region.Name}-nowhere", new { name = "Nowhere", position = new { lat = 95, lon = 0 } }),
            new($"{region.Name}-text", "\"no object\""),
        ]);
        Assert.Contains(await Get<IntakeInfo[]>("intake", Publisher), i => i.Id == delivery && i.Complete && i.Records == 7);

        var batch = await Seal(delivery);
        Assert.Equal((4, BatchStatus.Checked, "Test Editor"), (batch.Records, batch.Status, batch.SealedBy));
        var findings = batch.Findings.ToDictionary(f => f.Code);
        Assert.Equal(
            [("invalid_record", 3, "warning"), ("invalid_value", 5, "warning"), ("outside_area", 1, "warning"), ("unknown_category", 2, "info")],
            findings.Values.OrderBy(f => f.Code).Select(f => (f.Code, f.Count, f.Severity)));
        Assert.Contains("website 1", findings["invalid_value"].Detail);
        Assert.Contains("quantum_shrine 1", findings["unknown_category"].Detail);
        Assert.Equal(revision, await Platform.Scalar<long>("select max(id) from catalog.revision"));
        Assert.Equal(0L, await Platform.Scalar<long>($"select count(*) from intake.record where batch_id = {delivery}"));
        await Fails(await Publisher.PostAsync($"/api/v1/intake/{delivery}/seal", null), HttpStatusCode.NotFound, "not_found");

        batch = await Publish(batch);
        Assert.Equal((BatchStatus.Published, 4, 4), (batch.Status, batch.Result!.Created, batch.Result.PlacesChanged));
        var good = await Place($"{region.Name}-good");
        Assert.Equal(("Good", "cafe", "AT", null), (good.Name, good.Category, good.Address!.Country, good.Website));
        Assert.False(good.OpeningHours.HasValue);
        Assert.DoesNotContain("source_wikidata", good.Facts.Keys);
        var claims = (await Get<PlaceSources>($"places/{good.Id}/sources")).Records[0].Claims;
        Assert.Equal(("Q42", false), (claims["source_wikidata"].GetString(), claims.ContainsKey("source_wikipedia")));
        Assert.Equal("arts_and_entertainment", (await Get<PlaceSources>($"places/{await PlaceOf($"{region.Name}-fallback")}/sources"))
            .Records[0].Claims["source_category"][0].GetString());
        Assert.Equal(["other", "other"], [(await Place($"{region.Name}-strange")).Category, (await Place($"{region.Name}-plain")).Category]);
    }

    [Fact]
    public async Task Only_a_complete_delivery_can_be_sealed()
    {
        var region = NewRegion();
        var open = await Deliver(region, Many(region, 2), complete: false);
        await Fails(await Publisher.PostAsync($"/api/v1/intake/{open}/seal", null), HttpStatusCode.Conflict, "conflict");
        var foreign = await Deliver(region, Many(region, 1), source: "nobody");
        await Fails(await Publisher.PostAsync($"/api/v1/intake/{foreign}/seal", null), HttpStatusCode.Conflict, "conflict");

        var once = await Deliver(region, Many(region, 50));
        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Publisher.PostAsync($"/api/v1/intake/{once}/seal", null)));
        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.Created);

        var empty = await Seal(region, [new($"{region.Name}-x", new { name = "" })], Later);
        Assert.Equal((BatchStatus.Blocked, "empty"), (empty.Status, empty.Findings[0].Code));
    }

    [Fact]
    public async Task Whoever_searches_can_see_which_regions_are_known()
    {
        var region = NewRegion();
        await Import(region, Many(region, 3));
        var waiting = NewRegion();
        await Seal(waiting, Many(waiting, 3));
        var coverage = (await Get<ReferenceAnswer>("reference", Platform.Host.User("read"))).Coverage;
        Assert.DoesNotContain(coverage, c => c.Region == waiting.Name);
        var known = Assert.Single(coverage, c => c.Region == region.Name);
        Assert.Equal(("overture", region.Name, 3), (known.Source, known.Region, known.Records));
        Assert.Equal(region.Area, known.Bounds, (a, b) => Math.Abs(a - b) < 1e-9);
    }

    [Fact]
    public async Task The_same_delivery_again_changes_no_place()
    {
        var region = NewRegion();
        var records = Many(region, 30);
        var first = await Import(region, records);
        Assert.Equal((30, 0, 30), (first.Created, first.Open, first.PlacesChanged));
        var state = $"select md5(string_agg(p::text, '|' order by p.id)) from catalog.place p join catalog.record r on r.place_id = p.id where r.region = '{region.Name}'";
        var before = await Platform.Scalar<string>(state);

        var again = await Import(region, records);
        Assert.Equal((0, 0, 0, 30, 0, 0, 0), (again.Created, again.Matched, again.Changed, again.Unchanged, again.Open, again.Missing, again.PlacesChanged));
        // A newer release that says the same only confirms it.
        var newer = await Import(region, records, Later);
        Assert.Equal((30, 0), (newer.Unchanged, newer.PlacesChanged));
        Assert.Equal(before, await Platform.Scalar<string>(state));
        Assert.Equal(Later, (await Place(records[0].Id)).Facts["name"].Source.Release);
    }

    [Fact]
    public async Task Many_missing_records_block_a_delivery()
    {
        var region = NewRegion();
        var records = Many(region, 20);
        await Import(region, records);
        Assert.Equal(("some_missing", BatchStatus.Checked), await Sealed(records[2..]));
        Assert.Equal(("many_missing", BatchStatus.Blocked), await Sealed(records[3..]));

        var batch = await Seal(region, records[8..], Later);
        Assert.Equal(8, batch.Findings.Single(f => f.Code == "many_missing").Count);
        await Fails(await TryPublish(batch.Id), HttpStatusCode.Conflict, "conflict");
        var before = await Place(records[0].Id);
        var result = (await Publish(batch, force: true)).Result!;
        Assert.Equal((8, 12, 0), (result.Missing, result.Unchanged, result.PlacesChanged));

        // Missing closes nothing.
        var gone = await Place(records[0].Id);
        Assert.Equal((before.Revision, OperatingStatus.Unknown), (gone.Revision, gone.OperatingStatus));
        Assert.True((await Get<PlaceSources>($"places/{gone.Id}/sources")).Records[0].Missing);

        Assert.Equal((0, 20, 0), await Import(region, records, "2026-03-01.0") is var back ? (back.Missing, back.Unchanged, back.PlacesChanged) : default);
        Assert.False((await Get<PlaceSources>($"places/{gone.Id}/sources")).Records[0].Missing);

        async Task<(string, BatchStatus)> Sealed(Delivered[] some) => await Seal(region, some, Later) is var b ? (b.Findings[0].Code, b.Status) : default;
    }

    [Fact]
    public async Task An_older_release_and_a_smaller_area_block_a_delivery()
    {
        var region = NewRegion();
        var records = Many(region, 3);
        await Import(region, records, "2026-02-01.10");
        var older = await Seal(region, records, "2026-02-01.9");
        Assert.Equal((BatchStatus.Blocked, "older_release"), (older.Status, Assert.Single(older.Findings).Code));

        var area = region.Area;
        area[2] -= 0.01;
        var smaller = await Seal(await Deliver(Database, region.Name, area, records, "2026-02-01.11"));
        Assert.Equal((BatchStatus.Blocked, "smaller_area"), (smaller.Status, Assert.Single(smaller.Findings).Code));
        area[2] += 0.02;
        Assert.Empty((await Seal(await Deliver(Database, region.Name, area, records, "2026-02-01.11"))).Findings);
    }

    [Fact]
    public async Task An_overtaken_delivery_is_not_published()
    {
        var region = NewRegion();
        var old = await Seal(region, Many(region, 3));
        await Import(region, Many(region, 3), Later);
        old = await Publish(old);
        Assert.Equal((BatchStatus.Blocked, null, null), (old.Status, old.PublishedRevision, old.DecidedBy));
        Assert.Contains("older_release", old.Failure);
        Assert.Contains(old.Findings, f => f.Code == "older_release");
        // Now the person knows.
        Assert.Equal((BatchStatus.Published, null), await Publish(old, force: true) is var b ? (b.Status, b.Failure) : default);
    }

    [Fact]
    public async Task A_rejected_delivery_stays_rejected()
    {
        var region = NewRegion();
        var batch = await Seal(region, Many(region, 3));
        var response = await Publisher.PostAsJsonAsync($"/api/v1/batches/{batch.Id}/reject", new { note = "Test data" });
        Assert.Equal((BatchStatus.Rejected, "Test Editor"), await Read<BatchInfo>(response) is var b ? (b.Status, b.DecidedBy) : default);
        await Fails(await TryPublish(batch.Id, force: true), HttpStatusCode.Conflict, "conflict");
        await Fails(await Publisher.PostAsJsonAsync($"/api/v1/batches/{batch.Id}/reject", new { }), HttpStatusCode.Conflict, "conflict");
        await Fails(await TryPublish(999_999), HttpStatusCode.NotFound, "not_found");
        await Fails(await Publisher.GetAsync("/api/v1/batches/999999"), HttpStatusCode.NotFound, "not_found");
        Assert.Equal(0L, await Platform.Scalar<long>($"select count(*) from catalog.batch_record where batch_id = {batch.Id}"));
    }

    [Fact]
    public async Task Only_the_last_deliveries_keep_their_records()
    {
        var region = NewRegion();
        var rejected = await Seal(region, Many(region, 2));
        for (var i = 1; i <= 4; i++)
        {
            await Import(region, Many(region, 2), $"2026-0{i}-01.0");
        }

        Assert.Equal(
            ["2026-01-01.0 2", "2026-03-01.0 2", "2026-04-01.0 2"],
            await Platform.Scalar<string[]>($"""
                select array_agg(line order by line) from (
                  select b.release || ' ' || count(*) as line from catalog.batch b join catalog.batch_record r on r.batch_id = b.id
                  where b.region = '{region.Name}' group by b.id) lines
                """));
        Assert.Equal(5, (await Get<BatchInfo[]>("batches", Publisher)).Count(b => b.Region == region.Name));
        Assert.Equal(BatchStatus.Checked, (await Get<BatchInfo>($"batches/{rejected.Id}", Publisher)).Status);
    }

    [Fact]
    public async Task Another_confidence_changes_no_facts()
    {
        var region = NewRegion();
        var record = Many(region, 1)[0];
        await Import(region, [record]);
        var place = await Place(record.Id);
        var prominence = await Platform.Scalar<float>($"select prominence from catalog.place where id = '{place.Id}'");
        var result = await Import(region, [record with { Confidence = 0.2f }], Later);
        Assert.Equal((1, 0, 0), (result.Unchanged, result.Changed, result.PlacesChanged));
        Assert.Equal(place.Revision, (await Place(record.Id)).Revision);
        Assert.True(await Platform.Scalar<float>($"select prominence from catalog.place where id = '{place.Id}'") < prominence);
    }

    [Fact]
    public async Task A_correction_survives_and_conflicts_with_news()
    {
        var region = NewRegion();
        var id = $"{region.Name}-a";
        await Import(region, [new(id, Claims(region, "Wrong spelling", phone: "+43 1 5550100"))]);
        var place = await Edit(await Place(id), Entry("name", "Right spelling"));

        var result = await Import(region, [new(id, Claims(region, "Wrong spelling", phone: "+43 1 5550101"))], Later);
        Assert.Equal((1, 1, 0), (result.Changed, result.PlacesChanged, result.Open));
        place = await Place(id);
        Assert.Equal(("Right spelling", "+43 1 5550101", 0), (place.Name, place.Phone, place.Conflicts.Count));

        await Import(region, [new(id, Claims(region, "Wrong spellings", phone: "+43 1 5550101"))], "2026-03-01.0");
        place = await Place(id);
        Assert.Equal(("Right spelling", "name"), (place.Name, Assert.Single(place.Conflicts)));
        Assert.Equal("Wrong spellings", place.Facts["name"].Alternatives[0].Value.GetString());
        var history = await Get<HistoryItem[]>($"places/{place.Id}/history");
        Assert.Equal(["import", "import", "edit", "import"], history.Select(h => h.Action));
    }

    [Fact]
    public async Task A_record_finds_the_place_somebody_entered()
    {
        var region = NewRegion();
        var entered = await Create("Glass Museum", lat: region.Lat + 0.05, lon: region.Lon + 0.05);
        var result = await Import(region, [new($"{region.Name}-g", Claims(region, "Glass Museum", 15, phone: "+43 1 5550100"))]);
        Assert.Equal((0, 1, 1), (result.Created, result.Matched, result.PlacesChanged));
        var place = await Place($"{region.Name}-g");
        Assert.Equal((entered.Id, "+43 1 5550100", "Glass Museum"), (place.Id, place.Phone, place.Name));
        var record = Assert.Single((await Get<PlaceSources>($"places/{place.Id}/sources")).Records);
        Assert.Equal(("matched", null), (record.LinkKind, record.LinkedBy));
        Assert.Contains("same_kind", Assert.Single(record.Evidence!).Reasons);

        // Another source finds it as well; a second record of the first one does not.
        Assert.Equal(1, (await Import(region, [new($"{region.Name}-o", Claims(region, "Glass Museum", 5))], source: "osm")).Matched);
        result = await Import(region, [new($"{region.Name}-g", Claims(region, "Glass Museum", 15, phone: "+43 1 5550100")), new($"{region.Name}-h", Claims(region, "Glass Museum", 10))], Later);
        Assert.Equal((1, 0, 1), (result.Created, result.Matched, result.Unchanged));
        Assert.NotEqual(place.Id, await PlaceOf($"{region.Name}-h"));
    }

    [Fact]
    public async Task Two_sources_tell_more_than_one()
    {
        var region = NewRegion();
        var phone = "+43 1 5550100";
        await Import(region, [new($"{region.Name}-a", new
        {
            name = "Quellenhof Palace Austria", position = region.Point(0), source_category = new[] { "services_and_business" },
            phone, website = "https://quellenhof.example", address = new { street = "16 RINGSTRAßE" },
        })]);
        var before = await Place($"{region.Name}-a");
        var way = new Delivered($"{region.Name}-b", new
        {
            name = "Schloss Quellenhof",
            position = region.Point(20),
            source_category = new[] { "historic", "historic=castle" },
            phone,
            address = new { street = "Ringstraße 14-16" },
            source_wikidata = "Q42",
        }, null);
        Assert.Equal((1, 0, 0), await Import(region, [way], source: "osm") is var r ? (r.Matched, r.Created, r.Open) : default);

        var place = await Place(way.Id);
        Assert.Equal((before.Id, "Schloss Quellenhof", "historic_site", "Ringstraße 14-16"), (place.Id, place.Name, place.Category, place.Address!.Street));
        Assert.Equal("https://quellenhof.example", place.Website);
        Assert.Empty(place.Conflicts);
        // Whoever knows the name of the other source finds it too.
        var box = string.Join(',', region.Area.Select(d => d.ToString(CultureInfo.InvariantCulture)));
        Assert.Equal(place.Id, (await Get<SearchAnswer>($"places?q=quellenhof palace&bbox={box}")).Items[0].Id);

        var twin = new Delivered($"{region.Name}-c", new { name = "Schloss Quellenhof", position = region.Point(3000), source_category = new[] { "historic=castle" } }, null);
        await Import(region, [way, twin], Later, "osm");
        // Both have the name, and only one is in an encyclopedia.
        Assert.Equal(place.Id, (await Get<SearchAnswer>($"places?q=schloss quellenhof&bbox={box}")).Items[0].Id);
    }

    [Fact]
    public async Task Sources_put_a_park_further_apart_than_a_shop()
    {
        var region = NewRegion();
        await Import(region, [
            new($"{region.Name}-a", new { name = "Quellengarten", position = region.Point(0), source_category = new[] { "park" } }),
            new($"{region.Name}-b", new { name = "Quellenbuch", position = region.Point(0), source_category = new[] { "shopping", "bookstore" } })]);
        var result = await Import(region, [
            new($"{region.Name}-c", new { name = "Quellengarten", position = region.Point(190), source_category = new[] { "leisure=park" } }, null),
            new($"{region.Name}-d", new { name = "Quellenbuch", position = region.Point(190), source_category = new[] { "shop", "shop=books" } }, null)], source: "osm");
        Assert.Equal((1, 1, 1), (result.Matched, result.Created, result.Open));
        Assert.Equal(await PlaceOf($"{region.Name}-a"), await PlaceOf($"{region.Name}-c"));
    }

    /// <summary>Its middle is next to shops with its name, and nobody should have to say that these are something else.</summary>
    [Fact]
    public async Task A_district_is_none_of_the_places_in_it()
    {
        var region = NewRegion();
        Delivered Record(string id, string name, double north, params string[] category) =>
            new($"{region.Name}-{id}", new { name, position = region.Point(north), source_category = category });
        await Import(region, [Record("a", "Musterviertel", 5, "services_and_business"), Record("b", "Musterviertel Immobilien", 10), Record("c", "Musterviertel", 20, "arts_and_entertainment")]);
        var result = await Import(region, [Record("d", "Musterviertel", 0, "place", "place=suburb")], source: "osm");

        Assert.Equal((1, 0, 0), (result.Created, result.Matched, result.Open));
        Assert.Equal("district", (await Place($"{region.Name}-d")).Category);
    }

    [Fact]
    public async Task A_withdrawn_place_does_not_come_back()
    {
        var region = NewRegion();
        var place = await Create("Demolished Hall", lat: region.Lat + 0.05, lon: region.Lon + 0.05);
        await Place(await Try(place.Id, "withdraw", new { expectedRevision = place.Revision }));
        var id = $"{region.Name}-d";
        Assert.Equal((0, 1), await Import(region, [new(id, Claims(region, "Demolished Hall"))]) is var r ? (r.Created, r.Matched) : default);
        Assert.Equal((place.Id, Resolution.Withdrawn), ((await PlaceOf(id))!.Value, (await Get(place.Id)).Resolution));

        await Import(region, [new(id, Claims(region, "Demolished Halls"))], Later);
        Assert.Equal(Resolution.Withdrawn, (await Get(place.Id)).Resolution);
        Assert.Empty((await Get<SearchAnswer>("places?q=demolished hall")).Items);
    }

    [Fact]
    public async Task A_new_identifier_of_the_source_keeps_the_place()
    {
        var region = NewRegion();
        var (old, now) = ($"{region.Name}-old", $"{region.Name}-new");
        await Import(region, [new(old, Claims(region, "Moving Pictures", phone: "+43 1 5550100"), 0.9f)]);
        var place = await Place(old);
        var result = await Import(region, [new(now, Claims(region, "Moving Pictures Museum", 5), 0.3f)], Later);
        Assert.Equal((0, 1, 1), (result.Created, result.Matched, result.Missing));
        var renamed = await Place(now);
        // The old record does not outvote the one that replaced it.
        Assert.Equal((place.Id, "Moving Pictures Museum", null), (renamed.Id, renamed.Name, renamed.Phone));

        // Back again, while the place has a record: the source knows two places.
        result = await Import(region, [new(old, Claims(region, "Moving Pictures")), new(now, Claims(region, "Moving Pictures Museum", 5), 0.3f)], "2026-03-01.0");
        Assert.Equal((1, 1), (result.Created, result.Unchanged));
    }

    [Fact]
    public async Task A_merged_place_keeps_its_record()
    {
        var region = NewRegion();
        Delivered[] records = [new($"{region.Name}-1", Claims(region, "Twin House")), new($"{region.Name}-2", Claims(region, "Twin House", 3, phone: "+43 1 5550100"))];
        await Import(region, records);
        var (a, b) = (await Place(records[0].Id), await Place(records[1].Id));
        await Merge(b, a.Id);
        Assert.Equal((2, 0), await Import(region, records) is var r ? (r.Unchanged, r.PlacesChanged) : default);

        records[1] = new(records[1].Id, Claims(region, "Twin House", 3, phone: "+43 1 5550199"));
        await Import(region, records, Later);
        Assert.Equal("+43 1 5550199", (await Get(a.Id)).Place!.Phone);
        // The place is taken by the record of the merged one, too.
        await Import(region, [records[1], new($"{region.Name}-3", Claims(region, "Twin House", 1))], "2026-03-01.0");
        Assert.NotEqual(a.Id, await PlaceOf($"{region.Name}-3"));
    }

    [Fact]
    public async Task An_older_release_of_a_neighbour_does_not_undo_a_newer_one()
    {
        var (region, neighbour) = (NewRegion(), NewRegion());
        neighbour = region with { Name = neighbour.Name };
        var id = $"{region.Name}-shared";
        await Import(region, [new(id, Claims(region, "Border Post", phone: "+43 1 5550102"))], Later);
        var result = await Import(neighbour, [new(id, Claims(region, "Border Post", phone: "+43 1 5550101"))]);
        Assert.Equal((1, 0), (result.Unchanged, result.Changed));
        Assert.Equal("+43 1 5550102", (await Place(id)).Phone);

        result = await Import(neighbour, [new(id, Claims(region, "Border Post", phone: "+43 1 5550103"))], "2026-03-01.0");
        Assert.Equal((1, "+43 1 5550103"), (result.Changed, (await Place(id)).Phone));
        // From now on the neighbour is responsible.
        Assert.Equal(0, (await Import(region, Many(region, 1), "2026-04-01.0")).Missing);
    }

    [Fact]
    public async Task Compares_records_across_tiles()
    {
        var region = NewRegion();
        for (var i = 0; i < 12; i++)
        {
            await Create($"Landmark {(char)('A' + i)}{i * 7919}", lat: region.Lat + (0.008 * i), lon: region.Lon + 0.0199);
        }

        // 30 m to the east most of them are in another tile.
        var records = Enumerable.Range(0, 12).Select(i => new Delivered($"{region.Name}-{i}", new
        {
            name = $"Landmark {(char)('A' + i)}{i * 7919}",
            position = At(region.Lat + (0.008 * i), region.Lon + 0.0203),
            source_category = new[] { "museum" },
        })).ToArray();
        Assert.Equal((12, 0), await Import(region, records) is var r ? (r.Matched, r.Created) : default);
    }

    [Theory]
    [InlineData("2026-01-31.0", "2026-02-01.0", -1)]
    [InlineData("2026-01-31.10", "2026-01-31.9", 1)]
    [InlineData("v2", "v10", -1)]
    [InlineData("2026-01", "2026-01.1", -1)]
    [InlineData("a", "a", 0)]
    public void Orders_releases(string a, string b, int order) => Assert.Equal(order, Math.Sign(ReleaseOrder.Compare(a, b)));

    [Fact]
    public async Task Needs_the_permission_for_each_step()
    {
        using var anonymous = Platform.Host.CreateClient(new() { BaseAddress = new("https://localhost") });
        using var publisher = Platform.Host.User("publish");
        (HttpMethod Method, string Path, HttpClient[] Refused)[] calls =
        [
            (HttpMethod.Get, "intake", [Reader, Editor]), (HttpMethod.Post, "intake/1/seal", [Reader, Editor]),
            (HttpMethod.Get, "batches", [Reader, Editor]), (HttpMethod.Get, "batches/1", [Reader, Editor]),
            (HttpMethod.Post, "batches/1/publish", [Reader, Editor]), (HttpMethod.Post, "batches/1/reject", [Reader, Editor]),
            (HttpMethod.Get, "reviews", [Reader, publisher]), (HttpMethod.Post, "reviews/1/decide", [Reader, publisher]),
        ];
        foreach (var (method, path, refused) in calls)
        {
            Task<HttpResponseMessage> Send(HttpClient client)
            {
                var request = new HttpRequestMessage(method, $"/api/v1/{path}") { Content = JsonContent.Create(new { }) };
                return client.SendAsync(request);
            }

            await Fails(await Send(anonymous), HttpStatusCode.Unauthorized, "unauthenticated");
            foreach (var client in refused)
            {
                await Fails(await Send(client), HttpStatusCode.Forbidden, "forbidden");
            }
        }
    }

    [Fact]
    public async Task The_command_line_seals_and_publishes()
    {
        var region = NewRegion();
        await Deliver(region, Many(region, 10));
        await Deliver(region, Many(region, 10), Later, complete: false);
        var (exit, output) = await Run("publish", "--source", "overture", "--region", region.Name);
        Assert.True(exit == 0, output);
        Assert.Contains("Published as revision", output);
        Assert.Equal("command line", (await Get<BatchInfo[]>("batches", Publisher)).First(b => b.Region == region.Name).DecidedBy);
        Assert.NotNull(await PlaceOf($"{region.Name}-m9"));

        // Blocked first, and then the same batch with force.
        await Deliver(region, Many(region, 5), Later);
        (exit, output) = await Run("publish", "--source", "overture", "--region", region.Name);
        Assert.True(exit == 1 && output.Contains("many_missing"), output);
        (exit, output) = await Run("publish", "--source", "overture", "--region", region.Name, "--force");
        Assert.True(exit == 0, output);
        (exit, output) = await Run("publish", "--source", "overture", "--region", region.Name);
        Assert.True(exit == 1 && output.Contains("no complete delivery"), output);
        Assert.Equal(2, (await Run("publish", "--source", "overture")).Exit);
    }

    [Fact]
    public async Task The_command_line_derives_all_places_again()
    {
        const string State = "select md5(string_agg(p::text, '|' order by id)) from catalog.place p";
        var region = NewRegion();
        await Import(region, Many(region, 10));
        var expected = await Platform.Scalar<string>(State);
        // What other rules left behind.
        await Platform.Scalar<Guid>("update catalog.place set prominence = 0.123 where id = (select min(id::text)::uuid from catalog.place) returning id");
        Assert.NotEqual(expected, await Platform.Scalar<string>(State));

        var (exit, output) = await Run("resolve");
        Assert.True(exit == 0 && output.Contains("All places follow the rules"), output);
        Assert.Equal(expected, await Platform.Scalar<string>(State));
        Assert.Equal(2, (await Run("resolve", "--source", "overture")).Exit);
    }

    private async Task<(int Exit, string Output)> Run(params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet", [typeof(Program).Assembly.Location, .. arguments])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            Environment = { ["ConnectionStrings__Catalog"] = Platform.ConnectionString },
        };
        using var process = Process.Start(start)!;
        var output = await Task.WhenAll(process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
        await process.WaitForExitAsync();
        return (process.ExitCode, string.Concat(output));
    }
}
