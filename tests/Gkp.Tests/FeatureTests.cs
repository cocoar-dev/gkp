using Gkp.Platform.Api;

namespace Gkp.Tests;

/// <summary>A place has one category, but it can be several things besides it.</summary>
public sealed class FeatureTests(Platform platform) : DeliveryTests(platform)
{
    private static object Has(params Feature[] features) => Entry("features", features);

    private static Feature Is(string key, string? note = null) => new(key, note is null ? null : new(note, null));

    private async Task<Region> Town()
    {
        var region = NewRegion();
        Task Place(int nr, string name, string category, params object[] more) =>
            Create(name, category, region.Lat + 0.05 + (nr * 0.002), region.Lon + 0.05, more);
        await Place(1, "Zelle Neun", "bar", Has(Is("themed", "Gefängnis"), Is("speakeasy")));
        await Place(2, "Hinterzimmer", "pub", Has(Is("speakeasy", "Durch die Buchhandlung")));
        await Place(3, "Raumstation", "restaurant", Has(Is("themed")));
        await Place(4, "Luna", "bar");
        return region;
    }

    private async Task<IReadOnlyList<PlaceSummary>> Find(Region region, string question) =>
        (await Get<SearchAnswer>($"places?{question}&bbox={string.Join(',', region.Area)}")).Items;

    [Fact]
    public async Task A_search_finds_places_by_what_they_are_besides_their_category()
    {
        var town = await Town();
        async Task<IEnumerable<string>> Names(string question) => (await Find(town, question)).Select(p => p.Name).Order();
        foreach (var question in new[] { "feature=speakeasy", "q=speakeasy", "q=Speak-Easy%20Bars", "q=versteckte%20bar", "q=zimmer&feature=speakeasy", "category=food&feature=speakeasy" })
        {
            Assert.Contains("Hinterzimmer", await Names(question));
            Assert.DoesNotContain("Luna", await Names(question));
            Assert.DoesNotContain("Raumstation", await Names(question));
        }

        Assert.Equal(["Raumstation", "Zelle Neun"], await Names("q=themenbar"));
        Assert.Equal(["Hinterzimmer", "Raumstation", "Zelle Neun"], await Names("feature=speakeasy,themed"));
        Assert.Equal(["Zelle Neun"], await Names("category=bar&feature=speakeasy"));
        Assert.Equal(["Luna", "Zelle Neun"], await Names("category=bar"));
    }

    [Fact]
    public async Task A_place_tells_its_features_with_their_notes()
    {
        var found = Assert.Single(await Find(await Town(), "q=zelle"));
        Assert.Equal<Feature>([Is("speakeasy"), Is("themed", "Gefängnis")], found.Features);
        var place = (await Get(found.Id)).Place!;
        Assert.Equal<Feature>(found.Features, place.Features);

        // The order makes no difference, and what nobody says any more is gone.
        var same = await Edit(place, Has(Is("speakeasy"), Is("themed", "Gefängnis")));
        Assert.Equal(place.Facts["features"].Value.GetRawText(), same.Facts["features"].Value.GetRawText());
        Assert.Empty((await Retract(same, "features")).Features);
    }

    [Fact]
    public async Task The_reference_names_every_feature()
    {
        var features = (await Get<ReferenceAnswer>("reference")).Features;
        Assert.Equal([("speakeasy", "Speakeasy", "Speakeasy"), ("themed", "Themed bar", "Themenbar")], features.Select(f => (f.Key, f.En, f.De)));
    }
}
