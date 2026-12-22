using System.Net.Http.Json;
using Gkp.Platform.Api;

namespace Gkp.Tests;

/// <summary>Some sources have places where nobody ever was. They stay in the catalog, and nobody is sent there.</summary>
public sealed class DoubtTests(Platform platform) : DeliveryTests(platform)
{
    private const string Later = "2026-02-01.0";

    private static Delivered Said(
        Region region, string id, string name, double north, string? website = "https://example.org/", string? street = null, string? postcode = null) =>
        new($"{region.Name}-{id}", new
        {
            name,
            position = region.Point(north),
            source_category = new[] { "arts_and_entertainment", "museum" },
            website,
            address = street is null && postcode is null ? null : new { street, postcode, locality = "Musterstadt", country = "AT" },
        }, 0.9f);

    private static Delivered Surveyed(Region region, string id, string name, double north, string tag = "tourism=museum") => new($"{region.Name}-{id}", new
    {
        name,
        position = region.Point(north),
        source_category = new[] { tag.Split('=')[0], tag },
        address = new { street = "Museumsplatz 1", locality = "Musterstadt" },
    }, null);

    private async Task<IReadOnlyList<PlaceSummary>> Search(Region region, string text) =>
        (await Get<SearchAnswer>($"places?q={Uri.EscapeDataString(text)}&bbox={string.Join(',', region.Area)}")).Items;

    private async Task<bool?> Doubtful(Delivered record) => (await Place(record.Id)).PositionDoubtful;

    [Fact]
    public async Task The_confirmed_place_of_a_name_casts_doubt_on_its_copies()
    {
        var region = NewRegion();
        var copy = Said(region, "copy", "Glasmuseum Nord, Musterstadt", 4000, postcode: "1010");
        var branch = Said(region, "branch", "Glasmuseum Nord", -4000, street: "Beispielweg 1");
        await Import(region, [copy, branch]);
        Assert.Null(await Doubtful(copy));

        // The import does not touch the copy.
        var right = Surveyed(region, "right", "Glasmuseum Nord", 0);
        await Import(region, [right], source: "osm");
        Assert.Equal((true, null, null), (await Doubtful(copy), await Doubtful(branch), await Doubtful(right)));
        var found = await Search(region, "glasmuseum nord musterstadt");
        Assert.Equal((await PlaceOf(copy.Id), (bool?)true), ((Guid?)found[^1].Id, found[^1].PositionDoubtful));
        Assert.Equal([null, null], found.SkipLast(1).Select(p => p.PositionDoubtful));

        // Whoever kept a copy of the position learns of the doubt.
        var place = (await PlaceOf(copy.Id))!.Value;
        var response = await Reader.PostAsJsonAsync("/api/v1/places/resolve", new { items = new[] { new { id = place } } });
        Assert.True(Assert.Single((await Read<ResolveAnswer>(response)).Items).Place!.PositionDoubtful);

        var edited = await Edit(await Place(copy.Id), new { attribute = "position", value = region.Point(4000) });
        Assert.Null(edited.PositionDoubtful);
    }

    [Fact]
    public async Task An_address_somewhere_else_contradicts_the_position()
    {
        var region = NewRegion();
        Delivered[] neighbours = [.. Enumerable.Range(1, 5).Select(i => Said(region, $"n{i}", $"Haus der Kunst {i}", 60 * i, street: $"Beispielweg {i}", postcode: "1020"))];
        var far = Said(region, "far", "Uhrenmuseum", 1250, street: "Beispielweg 9", postcode: "1020");
        await Import(region, [.. neighbours, far]);
        Assert.True(await Doubtful(far));
        Assert.All(await Task.WhenAll(neighbours.Select(Doubtful)), Assert.Null);

        // Its source corrects the position.
        await Import(region, [.. neighbours, Said(region, "far", "Uhrenmuseum", 1100, street: "Beispielweg 9", postcode: "1020")], Later);
        Assert.Null(await Doubtful(far));
    }

    [Fact]
    public async Task A_name_alone_is_not_shown_before_others()
    {
        var region = NewRegion();
        var (name, known) = (Said(region, "name", "Puppenmuseum", 2000, website: null), Said(region, "known", "Puppenmuseum Shop und Café", 0));
        await Import(region, [name, known]);
        Assert.Equal([await PlaceOf(known.Id), await PlaceOf(name.Id)], (await Search(region, "puppenmuseum")).Select(p => (Guid?)p.Id));

        // A second source knows it.
        await Import(region, [Surveyed(region, "osm", "Puppenmuseum", 2010)], source: "osm");
        Assert.Equal((await PlaceOf(name.Id), null), ((Guid?)(await Search(region, "puppenmuseum"))[0].Id, await Doubtful(name)));
    }
}
