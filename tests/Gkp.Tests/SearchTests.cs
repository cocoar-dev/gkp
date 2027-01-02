using System.Net;
using Gkp.Platform.Api;

namespace Gkp.Tests;

public sealed class SearchTests(Platform platform) : PlatformTests(platform)
{
    private static bool _filled;

    private async Task<string[]> Names(string query)
    {
        await Fill();
        return [.. (await Search(query)).Items.Select(i => i.Name)];
    }

    private Task<SearchAnswer> Search(string query) => Get<SearchAnswer>($"places?{query}", Reader);

    /// <summary>The tests of a class run one after the other.</summary>
    private async Task Fill()
    {
        if (_filled)
        {
            return;
        }

        await Create("Schloss Schönbrunn", "historic_site", 48.1845, 16.3122);
        await Create("Stephansdom", "place_of_worship", 48.2085, 16.3731);
        await Create("Pension Stephansdom", "hotel", 48.2090, 16.3740);
        await Create("Albertina", "museum", 48.2046, 16.3680);
        await Create("Belvedere", "museum", 48.1915, 16.3809);
        await Create("Ordination Dr. Muster", "health", 48.2050, 16.3685);
        await Create("Altes Kino", "cinema", 48.2047, 16.3690, Entry("operating_status", "permanently_closed"));
        await Create("Praterstern", "station", 48.2185, 16.3920, Entry("aliases", new[] { "Wien Nord" }));
        foreach (var (street, postcode, lat) in new[] { ("Währinger Straße 12", "1090", 48.2300), ("Gumpendorfer Str. 5", "1060", 48.2320) })
        {
            await Create("Lesestoff", "store", lat, 16.3000, Entry("address", new { street, postcode, locality = "Wien", country = "AT" }));
        }

        await Create("QX Drogerie", "store", 48.2340, 16.3000, Entry("address", new { street = "Gumpendorfer Straße 9", locality = "Wien", country = "AT" }));
        await Create("Ylo", "store", 48.2360, 16.3000);
        foreach (var (name, category, street, postcode, locality, lat) in new[]
        {
            ("Imbiss", "fast_food", "Ground Floor, 4 EXAMPLETON STREET", "AB1 2CD", "Exampleton", 48.2380), ("Wirtshaus", "pub", "9 Exampleton St", "AB1 2CD", "Exampleton", 48.2381),
            ("Imbiss Nord", "fast_food", "4 Exampleton Street", "XY9 8ZZ", "Elsewhere", 48.2480),
        })
        {
            await Create(name, category, lat, 16.3000, Entry("address", new { street, postcode, locality, country = "GB" }));
        }

        await Platform.Import("overture", "city", Vienna);
        _filled = true;
    }

    [Theory]
    [InlineData("Schönbrunn", "Schloss Schönbrunn")]
    [InlineData("schoenbrunn", "Schloss Schönbrunn")]
    [InlineData("SCHONBRUNN", "Schloss Schönbrunn")]
    [InlineData("Stefansdom", "Stephansdom")]
    [InlineData("steph", "Stephansdom")]
    [InlineData("albertnia", "Albertina")]
    [InlineData("wien nord", "Praterstern")]
    [InlineData("a", "Albertina")]
    [InlineData("be", "Belvedere")]
    public async Task Finds_names_as_people_type_them(string query, string expected) =>
        Assert.Equal(expected, (await Names($"q={Uri.EscapeDataString(query)}"))[0]);

    [Theory]
    [InlineData("Lesestoff Währinger Straße", "1090")]
    [InlineData("lesestoff waehringer str", "1090")]
    [InlineData("währinger straße lesestoff", "1090")]
    [InlineData("lesestoff gumpendorfer straße", "1060")]
    [InlineData("Lesestoff, Gumpendorfer Straße 5", "1060")]
    [InlineData("lesestoff 1060", "1060")]
    public async Task Finds_a_branch_by_its_address(string query, string postcode)
    {
        await Fill();
        var found = (await Search($"q={Uri.EscapeDataString(query)}")).Items;
        Assert.Equal(("Lesestoff", postcode), (found[0].Name, found[0].Address?.Postcode));
    }

    [Fact]
    public async Task Finds_a_branch_with_a_very_short_name_by_its_address() =>
        Assert.Equal("QX Drogerie", (await Names("q=" + Uri.EscapeDataString("qx gumpendorfer straße")))[0]);

    /// <summary>The name of the city is most of the question, and the name of the place does not have it.</summary>
    [Fact]
    public async Task Finds_a_short_name_that_is_asked_for_with_its_city() =>
        Assert.Equal("Ylo", (await Names("q=ylo%20vienna"))[0]);

    [Theory]
    [InlineData("Währinger Straße 12, 1090 Wien", "1090")]
    [InlineData("waehringerstr. 12", "1090")]
    [InlineData("12 Währinger Str", "1090")]
    [InlineData("Gumpendorfer Straße 5", "1060")]
    public async Task Finds_what_is_at_an_address(string query, string postcode)
    {
        await Fill();
        var found = (await Search($"q={Uri.EscapeDataString(query)}")).Items;
        Assert.Equal([("Lesestoff", postcode)], found.Select(p => (p.Name, p.Address?.Postcode)));
    }

    [Theory]
    [InlineData("4 Exampleton St, Somewhere, Exampleton AB1 2CD, UK", "Imbiss")]
    [InlineData("4 Exampleton Street Elsewhere", "Imbiss Nord,Imbiss")]
    [InlineData("4 Exampleton Street Exampleton", "Imbiss,Imbiss Nord")]
    [InlineData("8 Exampleton Street", "")]
    public async Task Finds_what_is_at_an_address_with_a_postcode_of_a_few_houses(string query, string names)
    {
        await Fill();
        var found = (await Search($"q={Uri.EscapeDataString(query)}")).Items.Select(p => p.Name);
        Assert.Equal(names, string.Join(',', found));
    }

    [Theory]
    [InlineData("4 Exampleton Street", "Imbiss,Imbiss Nord")]
    [InlineData("ab12cd", "Imbiss,Wirtshaus")]
    [InlineData("8 Exampleton Street AB1 2CD", "Imbiss,Wirtshaus")]
    public async Task Finds_all_that_fit_an_address_as_well(string query, string names)
    {
        await Fill();
        var found = (await Search($"q={Uri.EscapeDataString(query)}")).Items.Select(p => p.Name);
        Assert.Equal(names, string.Join(',', found.Order(StringComparer.Ordinal)));
    }

    [Fact]
    public async Task A_similar_name_is_no_answer_when_the_house_is_known()
    {
        await Fill();
        await Create("Exampleton Streat", "pub", 48.2490, 16.3000);
        Assert.Equal(["Exampleton Streat"], await Names("q=5%20Exampleton%20Street"));
        Assert.Equal(["Imbiss", "Imbiss Nord"], (await Names("q=4%20Exampleton%20Street")).Order());
    }

    [Fact]
    public async Task An_address_keeps_to_the_area_and_the_category()
    {
        Assert.Equal(["Imbiss"], await Names("q=4%20Exampleton%20Street&lat=48.2380&lon=16.3000&radius=100"));
        Assert.Equal(["Wirtshaus"], await Names("q=AB1%202CD&category=pub"));
    }

    [Fact]
    public async Task A_street_alone_does_not_find_what_is_in_it() =>
        Assert.DoesNotContain("Lesestoff", await Names("q=" + Uri.EscapeDataString("Währinger Straße")));

    [Fact]
    public async Task Finds_categories_by_their_name()
    {
        Assert.Equal(["Albertina", "Belvedere"], (await Names("q=museum")).Order());
        Assert.Equal(["Schloss Schönbrunn", "Stephansdom"], (await Names("q=" + Uri.EscapeDataString("sehenswürdigkeiten"))).Order().Where(n => n[0] == 'S'));
        Assert.Equal(["Praterstern"], await Names("q=bahnhof"));
        Assert.Equal(["Albertina"], await Names("q=albertina&category=sight"));
        Assert.Empty(await Names("q=albertina&category=food"));
    }

    /// <summary>With a well-known answer nothing that is only similar belongs to it, and without one it does.</summary>
    [Fact]
    public async Task Names_that_are_only_similar_come_when_no_place_has_the_words()
    {
        Assert.Equal(["Praterstern"], (await Names("q=praterstern")).Take(1));
        Assert.Contains("Stephansdom", await Names("q=stefansdom"));
        Assert.Contains("Stephansdom", await Names("q=stephansdm"));
        Assert.Equal("Schloss Schönbrunn", (await Names("q=" + Uri.EscapeDataString("schloss s")))[0]);
    }

    /// <summary>The nearest and the best known places are read from indexes of their own, each with the conditions of the question.</summary>
    [Fact]
    public async Task Keeps_to_the_area_with_every_index()
    {
        Assert.Equal(["Albertina"], await Names("q=museum&lat=48.2046&lon=16.3681&radius=800"));
        Assert.Equal(["Albertina"], await Names("q=museum&bbox=16.36,48.20,16.375,48.21"));
        Assert.Equal(["Albertina", "Belvedere"], (await Names("q=museum&bbox=16.0,48.0,16.8,48.4")).Order());
        Assert.Equal(["Belvedere"], await Names("q=b&bbox=16.375,48.19,16.385,48.20"));
        Assert.Empty(await Names("lat=48.2046&lon=16.3681&radius=5"));
    }

    [Fact]
    public async Task Shows_an_area()
    {
        const string Here = "lat=48.2046&lon=16.3681&radius=800";
        Assert.Equal(["Albertina", "Stephansdom", "Pension Stephansdom"], await Names(Here));
        Assert.Equal(["Albertina"], await Names($"{Here}&category=museum"));
        Assert.Contains("Altes Kino", await Names($"{Here}&includeClosed=true"));
        Assert.Contains("Ordination Dr. Muster", await Names($"{Here}&q=ordination"));
        Assert.Equal(["Pension Stephansdom"], await Names("q=stephansdom&lat=48.2090&lon=16.3740&radius=30"));
        Assert.Equal(["Stephansdom"], await Names("q=stephansdom&bbox=16.3730,48.2084,16.3735,48.2086"));
        Assert.InRange((await Search(Here)).Items[0].Metres!.Value, 1, 20);
        Assert.Equal(["Schloss Schönbrunn"], await Names("bbox=16.30,48.18,16.32,48.19"));
    }

    [Fact]
    public async Task Says_what_it_does_not_know()
    {
        await Fill();
        Assert.Equal(Coverage.Unknown, (await Search("q=albertina")).Coverage);
        Assert.Equal(Coverage.Covered, (await Search("bbox=16.3,48.18,16.4,48.22")).Coverage);
        Assert.Equal(Coverage.Partly, (await Search("bbox=16.5,48.18,16.8,48.22")).Coverage);
        Assert.Equal(Coverage.None, (await Search("lat=51.5&lon=-0.12&radius=500")).Coverage);
        Assert.Equal((true, 1), ((await Search("bbox=16.3,48.18,16.4,48.22&limit=1")).Truncated, (await Search("bbox=16.3,48.18,16.4,48.22&limit=1")).Items.Count));
        Assert.False((await Search("bbox=16.3,48.18,16.4,48.22")).Truncated);
    }

    [Theory]
    [InlineData("")]
    [InlineData("q=%20-")]
    [InlineData("category=museum")]
    [InlineData("lat=48&lon=16")]
    [InlineData("lat=48&radius=100")]
    [InlineData("q=x&lat=NaN&lon=16")]
    [InlineData("q=x&category=nonsense")]
    [InlineData("q=x&feature=nonsense")]
    [InlineData("bbox=16,48,15,49")]
    [InlineData("bbox=1,2,3")]
    [InlineData("q=x&limit=0")]
    [InlineData("q=x&limit=ten")]
    public async Task Refuses_questions_without_an_answer(string query) =>
        await Fails(await Reader.GetAsync($"/api/v1/places?{query}"), HttpStatusCode.BadRequest, "invalid");
}
