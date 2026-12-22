using Gkp.Platform.Api;

namespace Gkp.Tests;

/// <summary>People ask for a kind of place, and where to look for it.</summary>
public sealed class KindSearchTests(Platform platform) : DeliveryTests(platform)
{
    private const string Main = "Lindenallee 4", Side = "Seitengasse 1";

    private static readonly (string Name, string Category, double North, string? Street, bool Hidden)[] Places =
    [
        ("Beispielviertel", "district", 0, null, false),
        ("Zum Anker", "pub", 100, Side, false), ("Zur Glocke", "pub", 700, Main, true), ("Zur Krone", "pub", 4000, "Beispielviertelgasse 2", false),
        ("Zum Adler", "pub", 4100, Main, false), ("Beispielviertel Pub", "pub", 4500, Side, false),
        ("Pinakothek", "museum", 200, Side, false), ("Glyptothek", "museum", 4200, null, false),
        ("London", "district", 1500, null, false),
    ];

    /// <summary>A little-known district, what is in it, and what is at the other end of the town.</summary>
    private async Task<Region> Town()
    {
        var region = NewRegion();
        foreach (var (name, category, north, street, hidden) in Places)
        {
            List<object> more = street is null ? [] : [Entry("address", new { street, locality = "Musterstadt", country = "AT" })];
            if (hidden)
            {
                more.Add(Entry("features", new[] { new { key = "speakeasy" } }));
            }

            await Create(name, category, region.Lat + 0.05 + (north / 111_195.0), region.Lon + 0.05, [.. more]);
        }

        return region;
    }

    private async Task<string[]> Find(Region region, string question) =>
        [.. (await Get<SearchAnswer>($"places?{question}&bbox={string.Join(',', region.Area)}")).Items.Select(p => p.Name)];

    private Task<string[]> Ask(Region region, string text) => Find(region, $"q={Uri.EscapeDataString(text)}");

    [Fact]
    public async Task Finds_a_kind_by_its_other_words()
    {
        var town = await Town();
        foreach (var text in new[] { "museum", "museums", "Museen", "MUSEEN" })
        {
            Assert.Equal(["Glyptothek", "Pinakothek"], (await Ask(town, text)).Order());
        }

        foreach (var text in new[] { "pub", "pubs", "Kneipen" })
        {
            Assert.Equal(["Beispielviertel Pub", "Zum Adler", "Zum Anker", "Zur Glocke", "Zur Krone"], (await Ask(town, text)).Order());
        }
    }

    [Theory]
    [InlineData("pubs beispielviertel")]
    [InlineData("Beispielviertel Pubs")]
    [InlineData("Kneipen im Beispielviertel")]
    [InlineData("pubs in der Nähe vom Beispielviertel")]
    public async Task Finds_a_kind_in_a_district(string text)
    {
        var found = await Ask(await Town(), text);
        Assert.Equal(["Zum Anker", "Zur Glocke"], found.Take(2));
        // Somewhere else, but in a street that is called so.
        Assert.Contains("Zur Krone", found);
        Assert.DoesNotContain("Zum Adler", found);
        Assert.DoesNotContain("Pinakothek", found);
    }

    [Fact]
    public async Task What_is_called_like_the_question_comes_first() =>
        Assert.Equal(["Beispielviertel Pub", "Zum Anker", "Zur Glocke"], (await Ask(await Town(), "beispielviertel pub")).Take(3));

    [Fact]
    public async Task Finds_a_kind_in_a_street_and_in_a_whole_city()
    {
        var town = await Town();
        Assert.Equal(["Zum Adler", "Zur Glocke"], (await Ask(town, "pubs lindenallee")).Order());
        Assert.Equal(["Glyptothek", "Pinakothek"], (await Ask(town, "museen in london")).Order());
        var hidden = await Ask(town, "speakeasy beispielviertel");
        Assert.Equal("Zur Glocke", hidden[0]);
        Assert.DoesNotContain("Zum Anker", hidden);
    }

    [Fact]
    public async Task Says_when_there_are_more_of_a_kind()
    {
        var region = NewRegion();
        Delivered Place(string name, string tag, int nr) => new($"{region.Name}-{nr}", new
        {
            name,
            position = region.Point(nr * 5),
            source_category = new[] { tag.Split('=')[0], tag },
        }, 1);
        await Import(region, [Place("Lindenviertel", "place=suburb", 0), .. Enumerable.Range(1, 120).Select(nr => Place($"Haus {nr}", "amenity=pub", nr))], source: "osm");
        var question = $"places?q=pubs%20lindenviertel&bbox={string.Join(',', region.Area)}&limit=";
        Assert.True((await Get<SearchAnswer>(question + 10)).Truncated);
        Assert.True((await Get<SearchAnswer>(question + 200)).Truncated);
        Assert.False((await Get<SearchAnswer>(question.Replace("pubs", "hotels", StringComparison.Ordinal) + 200)).Truncated);
    }

    [Fact]
    public async Task Only_who_asks_for_a_district_gets_one()
    {
        var town = await Town();
        Assert.Equal("Beispielviertel", (await Ask(town, "beispielviertel"))[0]);
        Assert.Equal(["Beispielviertel", "London"], (await Find(town, "category=area")).Order());
        Assert.Equal(["Beispielviertel", "London"], (await Ask(town, "Stadtteile")).Order());
        foreach (var question in new[] { "limit=50", "category=sight" })
        {
            var found = await Find(town, question);
            Assert.Contains("Pinakothek", found);
            Assert.DoesNotContain("Beispielviertel", found);
        }
    }
}
