using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gkp.Platform.Api;
using Gkp.Platform.Editing;

namespace Gkp.Tests;

public sealed class EditingTests(Platform platform) : PlatformTests(platform)
{
    private static object Claims(string name, string? phone = null) =>
        new { name, category = "museum", position = At(48.2, 16.37), phone, source_category = new[] { "museum" } };

    [Fact]
    public async Task A_place_needs_no_import()
    {
        var place = await Create("Uhrenmuseum", more:
        [
            Entry("address", new { street = "Schulhof 2", postcode = "1010", locality = "Wien", country = "at" }),
            Entry("opening_hours", new { weekly = new[] { new { days = new[] { "tu" }, intervals = new[] { new { from = "10:00", until = "18:00", lastAdmission = "17:15" } } } } }),
            Entry("visit_minutes", 90),
            new { attribute = "website", value = "https://clocks.example", origin = new { url = "https://clocks.example/about", note = "Seen there", observedOn = "2026-12-01" } },
        ]);
        Assert.Equal(("Uhrenmuseum", "Europe/Vienna", 90, true), (place.Name, place.TimeZone, place.VisitMinutes, place.Curated));
        Assert.Equal("AT", place.Address!.Country);
        Assert.Equal(OperatingStatus.Unknown, place.OperatingStatus);

        var website = (await Get(place.Id)).Place!.Facts["website"].Source;
        Assert.Equal(("editorial", "https://clocks.example/about", new DateOnly(2026, 12, 1), "Test Editor"),
            (website.Key, website.Url, website.ObservedOn, website.RecordedBy));
        Assert.Null((await Get<PlaceAnswer>($"places/{place.Id}", Reader)).Place!.Facts["website"].Source.RecordedBy);

        var hours = await Get<HoursAnswer>($"places/{place.Id}/hours?from=2026-12-21&until=2026-12-22");
        Assert.Equal(["unknown", "open"], hours.Days.Select(d => d.Status));
        Assert.Equal(("17:15", true, true), (hours.Days[1].Intervals[0].LastAdmission, hours.Known, hours.HolidaysKnown));
    }

    [Fact]
    public async Task On_a_holiday_the_normal_week_promises_nothing()
    {
        var everyDay = new { weekly = new[] { new { days = new[] { "mo", "tu", "we", "th", "fr", "sa", "su" }, intervals = new[] { new { from = "10:00", until = "18:00" } } } } };
        async Task<(bool, string[])> Christmas(double lat, double lon)
        {
            var place = await Create("Every day", lat: lat, lon: lon, more: Entry("opening_hours", everyDay));
            var hours = await Get<HoursAnswer>($"places/{place.Id}/hours?from=2026-12-23&until=2026-12-28");
            return (hours.HolidaysKnown, [.. hours.Days.Select(d => d.Status == "unknown" ? d.Reason : d.Status)]);
        }

        var (known, days) = await Christmas(48.2, 16.37);
        Assert.True(known);
        Assert.Equal(["open", "special_day", "holiday", "holiday", "open", "open"], days);
        (known, days) = await Christmas(51.5, -0.12);
        Assert.True(known);
        Assert.Equal(["open", "special_day", "holiday", "holiday", "open", "holiday"], days);
        // Nobody listed the holidays of Portugal.
        (known, days) = await Christmas(38.7, -9.14);
        Assert.False(known);
        Assert.All(days, status => Assert.Equal("open", status));
    }

    [Fact]
    public async Task A_closed_place_is_never_open()
    {
        var place = await Create("Closed", more:
            Entry("opening_hours", new { weekly = new[] { new { days = new[] { "tu" }, intervals = new[] { new { from = "10:00", until = "18:00" } } } } }));
        async Task<(string, string)> Tuesday()
        {
            var day = (await Get<HoursAnswer>($"places/{place.Id}/hours?from=2026-12-22&until=2026-12-22")).Days.Single();
            return (day.Status, day.Reason);
        }

        Assert.Equal(("open", "weekly"), await Tuesday());
        place = await Edit(place, Entry("operating_status", "temporarily_closed"));
        Assert.Equal(("unknown", "temporarily_closed"), await Tuesday());
        await Edit(place, Entry("operating_status", "permanently_closed"));
        Assert.Equal(("closed", "permanently_closed"), await Tuesday());
    }

    [Fact]
    public async Task Hours_nobody_knows_are_unknown()
    {
        var place = await Create("No hours");
        var hours = await Get<HoursAnswer>($"places/{place.Id}/hours");
        Assert.False(hours.Known);
        Assert.Equal(Enumerable.Repeat("unknown", 7), hours.Days.Select(d => d.Status));
        await Fails(await Editor.GetAsync($"/api/v1/places/{place.Id}/hours?from=2026-12-21&until=2028-12-22"), HttpStatusCode.BadRequest, "invalid");
        await Fails(await Editor.GetAsync($"/api/v1/places/{Guid.NewGuid()}/hours"), HttpStatusCode.NotFound, "not_found");
    }

    [Fact]
    public async Task A_correction_conflicts_only_with_what_nobody_knew()
    {
        var id = Guid.CreateVersion7();
        await Platform.Import("overture", "a", Vienna, ("c1", id, Claims("Wrong", "+43 1 5550100")));
        var place = (await Get(id)).Place!;
        Assert.Equal(("Wrong", "overture", false), (place.Name, place.Facts["name"].Source.Key, place.Curated));
        Assert.DoesNotContain("source_category", place.Facts.Keys);

        place = await Edit(place, Entry("name", "Right"));
        Assert.Equal(("Right", 0), (place.Name, place.Conflicts.Count));

        // The source repeats itself: nothing to decide, and nothing changed.
        await Platform.Import("overture", "a", Vienna, ("c1", id, Claims("Wrong", "+43 1 5550100")));
        Assert.Equal(place.Revision, (await Get(id)).Place!.Revision);

        await Platform.Import("overture", "a", Vienna, ("c1", id, Claims("Third", "+43 1 5550100")));
        place = (await Get(id)).Place!;
        Assert.Equal(("Right", "name"), (place.Name, Assert.Single(place.Conflicts)));
        Assert.Equal("Third", Assert.Single(place.Facts["name"].Alternatives).Value.GetString());

        // Confirming is the same value again, entered by somebody who knows the new claim.
        place = await Edit(place, Entry("name", "Right"));
        Assert.Empty(place.Conflicts);

        // Taking the source back.
        place = await Retract(place, "name");
        Assert.Equal(("Third", "overture"), (place.Name, place.Facts["name"].Source.Key));
        await Fails(await TryEdit(id, place.Revision, retract: ["name"]), HttpStatusCode.Conflict, "conflict");

        var sources = await Get<PlaceSources>($"places/{id}/sources");
        Assert.Equal(2, sources.Entries.Count(e => e.RetractedRevision is not null && e.RetractedBy == "Test Editor"));
        Assert.Equal("c1", Assert.Single(sources.Records).ExternalId);
    }

    [Fact]
    public async Task A_pinned_entry_never_conflicts()
    {
        var id = Guid.CreateVersion7();
        await Platform.Import("overture", "p", Vienna, ("p1", id, Claims("First")));
        await Edit((await Get(id)).Place!, new { attribute = "name", value = "Fixed", pinned = true });
        await Platform.Import("overture", "p", Vienna, ("p1", id, Claims("Second")));
        var place = (await Get(id)).Place!;
        Assert.Equal(("Fixed", 0, true), (place.Name, place.Conflicts.Count, place.Facts["name"].Source.Pinned));
    }

    [Fact]
    public async Task Two_people_do_not_overwrite_each_other()
    {
        var place = await Create("Contested");
        var changed = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => TryEdit(place.Id, place.Revision, [Entry("phone", $"+43 1 555010{i}")])));
        Assert.Single(changed, r => r.StatusCode == HttpStatusCode.OK);
        foreach (var refused in changed.Where(r => r.StatusCode != HttpStatusCode.OK))
        {
            await Fails(refused, HttpStatusCode.Conflict, "revision_changed");
        }

        Assert.Equal(1L, await Platform.Scalar<long>($"select count(*) from catalog.entry where place_id = '{place.Id}' and attribute = 'phone'"));
    }

    [Fact]
    public async Task Withdrawing_keeps_the_identifier()
    {
        var place = await Create("Not a place");
        var withdrawn = await Place(await Try(place.Id, "withdraw", new { expectedRevision = place.Revision, note = "Entered by mistake" }));
        Assert.Equal(Resolution.Withdrawn, (await Get(place.Id)).Resolution);
        Assert.Empty((await Get<SearchAnswer>("places?q=not a place")).Items);
        await Fails(await Try(place.Id, "withdraw", new { expectedRevision = withdrawn.Revision }), HttpStatusCode.Conflict, "conflict");

        await Place(await Try(place.Id, "reinstate", new { expectedRevision = withdrawn.Revision }));
        Assert.Equal(Resolution.Active, (await Get(place.Id)).Resolution);
        Assert.Equal(["reinstate", "withdraw", "create"], (await Get<HistoryItem[]>($"places/{place.Id}/history")).Select(h => h.Action));
    }

    [Fact]
    public async Task The_history_says_who_changed_what()
    {
        var place = await Create("Before");
        await Edit(place, Entry("name", "After"), Entry("phone", "+43 1 5550100"));
        var history = await Get<HistoryItem[]>($"places/{place.Id}/history");
        Assert.Equal(("edit", "Test Editor"), (history[0].Action, history[0].Actor));
        Assert.Equal(["name", "phone"], history[0].Changes.Select(c => c.Attribute));
        Assert.Equal(("Before", "After"), (history[0].Changes[0].Before!.Value.GetString(), history[0].Changes[0].After!.Value.GetString()));
        Assert.Null(history[0].Changes[1].Before);
        Assert.Equal(["category", "name", "position"], history[1].Changes.Select(c => c.Attribute));
    }

    [Fact]
    public async Task An_entry_ends_at_its_time()
    {
        var id = Guid.CreateVersion7();
        await Platform.Import("overture", "e", Vienna, ("e1", id, new { name = "Seasonal", category = "park", position = At(48.2, 16.37), operating_status = "operational" }));
        var until = DateTimeOffset.UtcNow.AddHours(1);
        var place = await Edit((await Get(id)).Place!, new { attribute = "operating_status", value = "temporarily_closed", validUntil = until });
        Assert.Equal(OperatingStatus.TemporarilyClosed, place.OperatingStatus);

        var editor = Platform.Service<PlaceEditor>();
        Assert.Equal(0, await editor.Expire(default));
        Platform.Host.Clock.Ahead = TimeSpan.FromHours(2);
        try
        {
            Assert.Equal(1, await editor.Expire(default));
            place = (await Get(id)).Place!;
            Assert.Equal((OperatingStatus.Operational, "overture"), (place.OperatingStatus, place.Facts["operating_status"].Source.Key));
            Assert.Equal("expire", (await Get<HistoryItem[]>($"places/{id}/history"))[0].Action);
        }
        finally
        {
            Platform.Host.Clock.Ahead = default;
        }
    }

    [Fact]
    public async Task A_place_never_loses_its_name()
    {
        var place = await Create("Lasting");
        await Fails(await TryEdit(place.Id, place.Revision, retract: ["name"]), HttpStatusCode.Conflict, "conflict");
        await Fails(
            await TryEdit(place.Id, place.Revision, [new { attribute = "name", value = "For now", validUntil = DateTimeOffset.UtcNow.AddDays(1) }]),
            HttpStatusCode.Conflict, "conflict");
        Assert.Equal(("Lasting", place.Revision), ((await Get(place.Id)).Place!.Name, (await Get(place.Id)).Place!.Revision));
    }

    [Theory]
    [InlineData("name", "\"  \"")]
    [InlineData("name", "\"nul\\u0000\"")]
    [InlineData("name", "\"half \\ud800\"")]
    [InlineData("name", "7")]
    [InlineData("category", "\"castle_in_the_air\"")]
    [InlineData("features", "[]")]
    [InlineData("features", """["speakeasy"]""")]
    [InlineData("features", """[{"key":"nonsense"}]""")]
    [InlineData("features", """[{"key":"themed"},{"key":"themed"}]""")]
    [InlineData("features", """[{"key":"themed","note":"Prison"}]""")]
    [InlineData("features", """[{"key":"themed","theme":{"en":"Prison"}}]""")]
    [InlineData("position", """{"lat":91,"lon":0}""")]
    [InlineData("position", """{"lat":"48","lon":16}""")]
    [InlineData("website", "\"javascript:alert(1)\"")]
    [InlineData("address", """{"planet":"Earth"}""")]
    [InlineData("operating_status", "\"unknown\"")]
    [InlineData("opening_hours", """{"weekly":[{"days":["mo"],"intervals":[{"from":"9","until":"18:00"}]}]}""")]
    [InlineData("opening_hours", """{"exceptions":[{"from":"2026-12-24","until":"2026-12-24","intervals":[],"note":"\u0000"}]}""")]
    [InlineData("visit_minutes", "1.5")]
    [InlineData("colour", "\"red\"")]
    public async Task Refuses_values_of_the_wrong_form(string attribute, string value)
    {
        var entries = $$"""{"entries":[{"attribute":"{{attribute}}","value":{{value}}}]}""";
        await Fails(await Editor.PostAsync("/api/v1/places", new StringContent(entries, null, "application/json")), HttpStatusCode.BadRequest, "invalid");
    }

    [Theory]
    [InlineData("""{"entries":[]}""")]
    [InlineData("""{"expectedRevision":"1","entries":[]}""")]
    [InlineData("""{"expectedRevision":1,"entry":[]}""")]
    [InlineData("""{"expectedRevision":1}""")]
    [InlineData("""{"expectedRevision":1,"entries":[null]}""")]
    [InlineData("""{"expectedRevision":1,"entries":[],"retract":[null]}""")]
    [InlineData("{")]
    public async Task Refuses_requests_that_are_not_in_the_contract(string body)
    {
        var response = await Editor.PutAsync($"/api/v1/places/{Guid.NewGuid()}/entries", new StringContent(body, null, "application/json"));
        await Fails(response, HttpStatusCode.BadRequest, "invalid");
    }

    [Fact]
    public async Task Finds_a_place_that_exists_already()
    {
        var place = await Create("Café Prückel", "cafe", 48.2075, 16.3795);
        var similar = await Editor.PostAsJsonAsync("/api/v1/places/similar", new { name = "Cafe Prückel Wien", position = At(48.2076, 16.3796) });
        var found = Assert.Single((await Read<SimilarPlace[]>(similar)), s => s.Place.Id == place.Id);
        Assert.Equal("same", found.Evidence.Verdict);
    }

    [Fact]
    public async Task Counts_the_catalog()
    {
        await Create("Counted");
        var quality = await Get<QualityAnswer>("quality");
        Assert.Equal(quality.Places, quality.Categories.Sum(c => c.Count));
        Assert.Equal(quality.Places, quality.Attributes.Single(a => a.Key == "name").Count);
        var reference = await Get<ReferenceAnswer>("reference");
        Assert.Contains(reference.Sources, s => s.Key == "osm" && s.Attribution is not null);
        Assert.All(reference.Categories, c => Assert.NotEmpty(c.Emoji));
    }
}
