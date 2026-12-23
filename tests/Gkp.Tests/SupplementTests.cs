using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gkp.Platform.Api;

namespace Gkp.Tests;

/// <summary>A source that only adds to places of others, which name them by its identifiers.</summary>
public sealed class SupplementTests(Platform platform) : DeliveryTests(platform)
{
    private const string Later = "2026-02-01.0";

    /// <summary>A place of another source that names an item.</summary>
    private static Delivered Named(Region region, string id, string name, string? item, double north = 0) => new($"{region.Name}-{id}", new
    {
        name,
        position = region.Point(north),
        source_category = new[] { "tourism", "tourism=museum" },
        source_wikidata = item,
    }, null);

    private static Delivered Item(Region region, string id, string name, double north = 0, int articles = 50) => new(id, new
    {
        name,
        position = region.Point(north),
        website = $"https://{id.ToLowerInvariant()}.example/",
        short_description = new { de = $"{name} in Musterstadt" },
        source_articles = articles,
    }, null);

    private static string NewItem(Region region, int nr = 1) => $"Q{region.Name.Split('-')[1]}{nr:000}";

    private Task<BatchResult> Supplement(Region region, IReadOnlyList<Delivered> items, string release = "2026-01-01.0") => Import(region, items, release, "wikidata");

    [Fact]
    public async Task An_item_adds_to_the_place_that_names_it()
    {
        var region = NewRegion();
        var item = NewItem(region);
        Delivered[] places = [Named(region, "a", "Glasmuseum", item), Named(region, "b", "Uhrenmuseum", null, 30)];
        await Import(region, places, source: "osm");
        var before = await Prominence(places[0].Id);

        // Another name, and closer to the other place.
        var result = await Supplement(region, [Item(region, item, "House of Glass", 20)]);
        Assert.Equal((0, 1, 0, 1), (result.Created, result.Matched, result.Unlinked, result.PlacesChanged));
        var place = await Place(places[0].Id);
        Assert.Equal(("Glasmuseum", "House of Glass in Musterstadt", null), (place.Name, place.ShortDescription!.De, place.ShortDescription.En));
        Assert.Equal(("wikidata", "CC0-1.0"), (place.Facts["website"].Source.Key, place.Facts["website"].Source.License));
        Assert.Equal("museum", place.Category);
        Assert.Empty(place.Facts["category"].Alternatives);
        Assert.True(await Prominence(places[0].Id) > before);
        Assert.Null((await Place(places[1].Id)).ShortDescription);

        var found = Assert.Single((await Get<SearchAnswer>($"places?q=house+of+glass&bbox={string.Join(',', region.Area)}")).Items);
        Assert.Equal((place.Id, "House of Glass in Musterstadt"), (found.Id, found.ShortDescription!.De));

        var again = await Supplement(region, [Item(region, item, "House of Glass", 20)], Later);
        Assert.Equal((0, 0, 1, 0), (again.Matched, again.Changed, again.Unchanged, again.PlacesChanged));
        var other = await Supplement(region, [Item(region, item, "House of Glass", 20, articles: 60)], Later);
        Assert.Equal((0, 1, 0, 0), (other.Matched, other.Changed, other.Unchanged, other.PlacesChanged));
    }

    [Fact]
    public async Task An_item_never_becomes_a_place()
    {
        var region = NewRegion();
        await Import(region, [Named(region, "a", "Glasmuseum", NewItem(region))], source: "osm");
        var places = await Platform.Scalar<long>("select count(*) from catalog.place");
        // Nobody names the one, and the other is the district that has the name of the house.
        var result = await Supplement(region, [Item(region, NewItem(region, 2), "Glasmuseum"), Item(region, NewItem(region), "Musterstadt", 800)]);
        Assert.Equal((0, 0, 2, 0), (result.Created, result.Matched, result.Unlinked, result.PlacesChanged));
        Assert.Equal(places, await Platform.Scalar<long>("select count(*) from catalog.place"));
        Assert.Null(await PlaceOf(NewItem(region, 2)));

        // It says nothing about where the catalog knows places.
        var empty = NewRegion();
        await Supplement(empty, [Item(empty, NewItem(empty), "Glasmuseum")]);
        Assert.Equal(Coverage.None, (await Get<SearchAnswer>($"places?q=glasmuseum&bbox={string.Join(',', empty.Area)}")).Coverage);
        Assert.DoesNotContain((await Get<ReferenceAnswer>("reference")).Coverage, c => c.Source == "wikidata");
        Assert.Contains((await Get<QualityAnswer>("quality")).Coverage, c => c.Region == empty.Name);
    }

    [Fact]
    public async Task A_shop_is_not_what_was_in_its_rooms_before()
    {
        var region = NewRegion();
        var items = new[] { NewItem(region), NewItem(region, 2) };
        await Import(region, [.. items.Select((item, i) => new Delivered($"{region.Name}-{i}", new
        {
            name = $"Buchhandlung Muster {i}", position = region.Point(i * 60), source_category = new[] { "shop", "shop=books" }, source_wikidata = item,
        }, null))], source: "osm");
        var result = await Supplement(region, [Item(region, items[0], "Alte Apotheke"), Item(region, items[1], "Buchhandlung Muster 1", 60)]);
        Assert.Equal((1, 1), (result.Matched, result.Unlinked));
        Assert.Equal("store", (await Place($"{region.Name}-0")).Category);
        Assert.Null((await Place($"{region.Name}-0")).ShortDescription);
        Assert.NotNull((await Place($"{region.Name}-1")).ShortDescription);
    }

    [Fact]
    public async Task A_corrected_identifier_takes_the_wrong_facts_away()
    {
        var region = NewRegion();
        var (wrong, right) = (NewItem(region), NewItem(region, 2));
        await Import(region, [Named(region, "a", "Glasmuseum", wrong)], source: "osm");
        await Supplement(region, [Item(region, wrong, "Uhrenmuseum")]);
        Assert.Equal("Uhrenmuseum in Musterstadt", (await Place($"{region.Name}-a")).ShortDescription!.De);

        await Import(region, [Named(region, "a", "Glasmuseum", right)], Later, "osm");
        var result = await Supplement(region, [Item(region, right, "Glasmuseum")], Later);
        Assert.Equal((1, 1, 1), (result.Matched, result.Missing, result.PlacesChanged));
        var place = await Place($"{region.Name}-a");
        Assert.Equal("Glasmuseum in Musterstadt", place.ShortDescription!.De);
        Assert.Empty(place.Facts["short_description"].Alternatives);
        Assert.Null(await PlaceOf(wrong));

        // An item that is only missing still counts.
        await Import(region, [Named(region, "a", "Glasmuseum", right), Named(region, "b", "Uhrenmuseum", wrong, 60)], Later, "osm");
        Assert.Equal((1, 1), await Supplement(region, [Item(region, wrong, "Uhrenmuseum", 60)], Later) is var r ? (r.Matched, r.Missing) : default);
        Assert.Equal("Glasmuseum in Musterstadt", (await Place($"{region.Name}-a")).ShortDescription!.De);
    }

    [Fact]
    public async Task An_item_goes_along_with_a_merge_and_back()
    {
        var region = NewRegion();
        var item = NewItem(region);
        await Import(region, [Named(region, "a", "Glasmuseum", item), Named(region, "b", "Haus Nord", null, 60)], source: "osm");
        var (named, other) = (await Place($"{region.Name}-a"), await Place($"{region.Name}-b"));
        var merged = await Editor.PostAsJsonAsync($"/api/v1/places/{named.Id}/merge", new { expectedRevision = named.Revision, into = other.Id });
        Assert.Equal(HttpStatusCode.OK, merged.StatusCode);

        await Supplement(region, [Item(region, item, "Glasmuseum")]);
        other = (await Get(other.Id)).Place!;
        Assert.NotNull(other.ShortDescription);
        var parted = await Editor.PostAsJsonAsync($"/api/v1/places/{named.Id}/unmerge", new { expectedRevision = other.Revision });
        Assert.Equal(HttpStatusCode.OK, parted.StatusCode);
        Assert.Null((await Get(other.Id)).Place!.ShortDescription);
        Assert.NotNull((await Get(named.Id)).Place!.ShortDescription);
    }

    [Fact]
    public async Task A_person_knows_better_what_a_place_is()
    {
        var region = NewRegion();
        var item = NewItem(region);
        await Import(region, [Named(region, "a", "Glasmuseum", item)], source: "osm");
        await Supplement(region, [Item(region, item, "Glasmuseum")]);
        var place = await Edit(await Place($"{region.Name}-a"), Entry("short_description", new { de = "Museum für Glas", en = "museum of glass" }));
        Assert.Equal(new LocalizedText("Museum für Glas", "museum of glass"), place.ShortDescription);
        foreach (var value in new object[] { "text", new { }, new { fr = "musée" }, new { de = "" }, new { de = new string('x', 251) } })
        {
            var refused = await Editor.PutAsJsonAsync($"/api/v1/places/{place.Id}/entries",
                new { expectedRevision = place.Revision, entries = new[] { new { attribute = "short_description", value } } });
            await Fails(refused, HttpStatusCode.BadRequest, "invalid");
        }
    }

    [Fact]
    public async Task A_list_needs_no_further_question_to_show_its_hits()
    {
        var region = NewRegion();
        var item = NewItem(region);
        await Import(region, [Named(region, "a", "Glasmuseum", item)], source: "osm");
        await Supplement(region, [new(item, new { name = "Glasmuseum", position = region.Point(0), image = Picture() }, null)]);
        var entered = await Create("Glasmuseum Archiv", "museum", region.Area[1] + 0.01, region.Area[0] + 0.01);
        var hits = (await Get<SearchAnswer>($"places?q=glasmuseum&bbox={string.Join(',', region.Area)}")).Items;

        var place = await Place($"{region.Name}-a");
        var hit = hits.Single(h => h.Id == place.Id);
        Assert.NotNull(hit.Image);
        Assert.Equal((place.Image, place.TimeZone), (hit.Image, hit.TimeZone));
        Assert.Equal(["osm", "wikidata"], hit.Sources);
        Assert.Equal(["editorial"], hits.Single(h => h.Id == entered.Id).Sources);

        // An entry replaces one fact of a source, and the others stay.
        await Edit(place, Entry("phone", "+43 1 5550101"));
        Assert.Equal(["editorial", "osm", "wikidata"], (await Get<SearchAnswer>($"places?q=glasmuseum&bbox={string.Join(',', region.Area)}")).Items.Single(h => h.Id == place.Id).Sources);
        var named = (await Get<ReferenceAnswer>("reference")).Sources.ToDictionary(s => s.Key, s => s.Name);
        Assert.All(hits.SelectMany(h => h.Sources), key => Assert.NotEmpty(named[key]));
    }

    [Fact]
    public async Task A_picture_is_only_taken_with_its_license_and_from_where_it_can_be_checked()
    {
        var region = NewRegion();
        Delivered Item(int nr, object image) => new(NewItem(region, nr), new { name = $"Museum {nr}", position = region.Point(nr * 300), image }, null);
        await Import(region, [.. Enumerable.Range(1, 2).Select(nr => Named(region, $"{nr}", $"Museum {nr}", NewItem(region, nr), nr * 300))], source: "osm");
        await Supplement(region, [Item(1, Picture(smallUrl: "https://thumb.wikimedia.org/330px-a.jpg", width: 960, height: 640)), Item(2, Picture(url: "https://pictures.example/a.jpg"))]);
        var place = await Place($"{region.Name}-1");
        Assert.Equal(
            new Image("https://thumb.wikimedia.org/a.jpg", "https://thumb.wikimedia.org/330px-a.jpg", "https://commons.wikimedia.org/wiki/File:A.jpg", "Erika Muster", "CC BY 4.0", null, 960, 640),
            place.Image);
        Assert.Equal("wikidata", place.Facts["image"].Source.Key);
        Assert.Null((await Place($"{region.Name}-2")).Image);

        place = await Edit(place, Entry("image", Picture(author: null, license: "CC0", licenseUrl: "https://creativecommons.org/publicdomain/zero/1.0/")));
        Assert.Equal((null, "CC0", "https://creativecommons.org/publicdomain/zero/1.0/"), (place.Image!.Author, place.Image.License, place.Image.LicenseUrl));
        foreach (var value in new[]
        {
            "text", new { }, new { url = "https://upload.wikimedia.org/a.jpg" }, Picture(license: null), Picture(page: null), Picture(page: "File:A.jpg"),
            Picture(url: "http://upload.wikimedia.org/a.jpg"), Picture(url: "https://upload.wikimedia.org.example/a.jpg"), Picture(url: "https://upload.wikimedia.org:81/a.jpg"),
            Picture(smallUrl: "https://pictures.example/a.jpg"), Picture(width: 960), Picture(width: 0, height: 640), Picture(width: 960.5, height: 640), Picture(width: "960", height: 640),
            Picture(licenseUrl: "javascript:alert(1)"), Picture(license: ""), new { url = "https://upload.wikimedia.org/a.jpg", page = "https://a.example", license = "CC0", credit = "x" },
        })
        {
            var refused = await Editor.PutAsJsonAsync($"/api/v1/places/{place.Id}/entries",
                new { expectedRevision = place.Revision, entries = new[] { new { attribute = "image", value } } });
            await Fails(refused, HttpStatusCode.BadRequest, "invalid");
        }
    }

    [Fact]
    public async Task The_overview_shows_the_best_known_place_of_a_category_that_has_a_large_picture()
    {
        // No other test has a stadium.
        var region = NewRegion();
        Delivered Stadium(int nr) => new($"{region.Name}-{nr}", new
        {
            name = $"Arena {nr}",
            position = region.Point(nr * 300),
            source_category = new[] { "leisure", "leisure=stadium" },
            source_wikidata = NewItem(region, nr),
        }, null);
        Delivered Known(int nr, int articles, int width) => new(NewItem(region, nr), new
        {
            name = $"Arena {nr}",
            position = region.Point(nr * 300),
            source_articles = articles,
            image = Picture(url: $"https://thumb.wikimedia.org/{nr}.jpg", width: width, height: 600),
        }, null);
        await Import(region, [.. Enumerable.Range(1, 4).Select(Stadium)], source: "osm");
        await Supplement(region, [Known(1, 1, 1600), Known(2, 90, 1600), Known(3, 120, 400)]);

        async Task<CategoryOverview> Stadiums() => (await Get<OverviewAnswer>("overview")).Categories.Single(c => c.Key == "stadium");
        var overview = await Get<OverviewAnswer>("overview");
        Assert.Equal(overview.Places, overview.Categories.Sum(c => c.Count));
        var stadiums = await Stadiums();
        Assert.Equal((4, "https://thumb.wikimedia.org/2.jpg"), (stadiums.Count, stadiums.Image?.Url));

        // It follows the catalog: the next one that is known takes its place.
        await Edit(await Place($"{region.Name}-2"), Entry("operating_status", "permanently_closed"));
        stadiums = await Stadiums();
        Assert.Equal((3, "https://thumb.wikimedia.org/1.jpg"), (stadiums.Count, stadiums.Image?.Url));
    }

    private static object Picture(
        string url = "https://thumb.wikimedia.org/a.jpg", string? page = "https://commons.wikimedia.org/wiki/File:A.jpg", string? author = "Erika Muster",
        string? license = "CC BY 4.0", string? licenseUrl = null, string? smallUrl = null, object? width = null, object? height = null) =>
        new { url, smallUrl, page, author, license, licenseUrl, width, height };

    private async Task<float> Prominence(string record) =>
        await Platform.Scalar<float>($"select prominence from catalog.place where id = '{await PlaceOf(record)}'");
}
