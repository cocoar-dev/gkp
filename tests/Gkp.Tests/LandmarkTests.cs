using Gkp.Platform.Api;

namespace Gkp.Tests;

/// <summary>People say where a branch is by what is next to it, and its address does not know that.</summary>
public sealed class LandmarkTests(Platform platform) : DeliveryTests(platform)
{
    private const string Close = "Beispielweg 1", Walk = "Beispielweg 90", Far = "Musterallee 7";

    /// <summary>A well-known place, three branches of a café and a shop beside it.</summary>
    private async Task<Region> Town(string kind)
    {
        var region = NewRegion();
        var item = $"Q{region.Name.Split('-')[1]}900";
        Delivered Place(string name, string category, double north, string? street = null, string? wikidata = null) => new($"{region.Name}-{name}-{street}", new
        {
            name,
            position = region.Point(north),
            source_category = new[] { category.Split('=')[0], category },
            source_wikidata = wikidata,
            address = street is null ? null : new { street },
        }, 1);
        await Import(region,
        [
            Place("Musterturm", kind, 0, wikidata: item), Place("Buchbinder", "shop=books", 10),
            Place("Kaffeerösterei", "amenity=cafe", 800, Walk), Place("Kaffeerösterei", "amenity=cafe", -150, Close), Place("Kaffeerösterei", "amenity=cafe", 3000, Far),
        ], source: "osm");
        await Import(region, [new(item, new { name = "Example Tower", position = region.Point(0), source_articles = 60 }, null)], source: "wikidata");
        return region;
    }

    private async Task<IReadOnlyList<PlaceSummary>> Search(Region region, string text) =>
        (await Get<SearchAnswer>($"places?q={Uri.EscapeDataString(text)}&bbox={string.Join(',', region.Area)}")).Items;

    [Fact]
    public async Task A_landmark_tells_branches_apart()
    {
        var town = await Town("tourism=museum");
        foreach (var question in new[] { "Kaffeerösterei Musterturm", "example tower kaffeeroesterei", "kafferösterei musterturm" })
        {
            var found = await Search(town, question);
            Assert.Equal([Close, Walk], found.Take(2).Select(p => p.Address?.Street));
            Assert.DoesNotContain("Buchbinder", found.Select(p => p.Name));
        }

        // The question is about the landmark, and not about what is around it.
        Assert.Equal(["Musterturm"], (await Search(town, "example tower")).Select(p => p.Name));
    }

    /// <summary>It may move, and there are many with the same name. The question is about one of them near something else.</summary>
    [Fact]
    public async Task A_business_is_no_landmark()
    {
        var found = await Search(await Town("tourism=hotel"), "kaffeerösterei musterturm");
        Assert.Equal("Musterturm", found[0].Name);
    }
}
