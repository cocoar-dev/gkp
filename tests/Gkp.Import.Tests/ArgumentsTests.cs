namespace Gkp.Import.Tests;

public sealed class ArgumentsTests
{
    private static readonly Bounds Vienna = new(16.18, 48.11, 16.58, 48.33);

    private static readonly Region Austria = new(null, "https://regions.example/austria.poly", "AT", "https://regions.example/austria.osm.pbf");

    [Fact]
    public async Task A_known_region_needs_nothing_else()
    {
        var file = Region.Known["vienna"].Osm;
        Assert.Equal(new Arguments("overture", "vienna", Vienna, Country: "AT"), await Parse("overture", "--region", "vienna"));
        Assert.Equal(new Arguments("osm", "vienna", Vienna, File: file, Country: "AT"), await Parse("osm", "--region", "vienna"));
        // The extract says which items to ask for.
        Assert.Equal(new Arguments("wikidata", "vienna", Vienna, File: file, Country: "AT"), await Parse("wikidata", "--region", "vienna"));
    }

    [Fact]
    public async Task A_country_is_read_within_its_border()
    {
        Assert.Equal(
            new Arguments("osm", "austria", null, File: Austria.Osm, Border: Austria.Border, Country: "AT"), await Parse("osm", "--region", "austria"));
        // With an area of its own it is another region, whatever its name.
        Assert.Equal(new Arguments("overture", "austria", Vienna), await Parse("overture", "--region", "austria", "--bbox", "16.18,48.11,16.58,48.33"));
    }

    [Fact]
    public async Task A_delivery_can_answer_what_the_service_asked_for() =>
        Assert.Equal(7, (await Parse("overture", "--region", "austria", "--job", "7")).Job);

    [Fact]
    public async Task Any_region_can_be_given_with_its_area()
    {
        var area = new Bounds(-1.5, -2, 3, 4.25);
        Assert.Equal(
            new Arguments("overture", "somewhere", area, "2026-01-31.0"),
            await Parse("overture", "--region", "somewhere", "--bbox", "-1.5,-2,3,4.25", "--release", "2026-01-31.0"));
        Assert.Equal(
            new Arguments("osm", "somewhere", area, "2026-01-31", "some.osm.pbf"),
            await Parse("osm", "--region", "somewhere", "--bbox", "-1.5,-2,3,4.25", "--release", "2026-01-31", "--file", "some.osm.pbf"));
    }

    [Fact]
    public async Task The_latest_release_is_the_default() =>
        Assert.Equal(await Parse("overture", "--region", "vienna"), await Parse("overture", "--region", "vienna", "--release", "latest"));

    [Theory]
    [InlineData()]
    [InlineData("other", "--region", "vienna")]
    [InlineData("overture")]
    [InlineData("overture", "--region")]
    [InlineData("overture", "--region", "unknown")]
    [InlineData("overture", "--region", "vienna", "--region", "london")]
    [InlineData("overture", "--region", "vienna", "--force", "yes")]
    [InlineData("overture", "--region", "vienna", "--file", "some.osm.pbf")]
    [InlineData("overture", "--region", "vienna", "--release", "../other")]
    [InlineData("overture", "--region", "x", "--bbox", "1,2,3")]
    [InlineData("overture", "--region", "x", "--bbox", "1,2,3,4,5")]
    [InlineData("overture", "--region", "x", "--bbox", "3,2,1,4")]
    [InlineData("overture", "--region", "x", "--bbox", "1,2,NaN,4")]
    [InlineData("overture", "--region", "x", "--bbox", "1,2,3,400")]
    [InlineData("osm", "--region", "x", "--bbox", "1,2,3,4")]
    [InlineData("osm", "--region", "vienna", "--file", "")]
    [InlineData("osm", "--region", "vienna", "--file", "http://example.org/some.osm.pbf")]
    [InlineData("osm", "--region", "vienna", "--release", "latest")]
    [InlineData("osm", "--region", "vienna", "--release", "2026-02-30")]
    [InlineData("wikidata", "--region", "vienna", "--release", "2026-01-31")]
    [InlineData("wikidata", "--region", "x", "--bbox", "1,2,3,4")]
    [InlineData("overture", "--region", "vienna", "--job", "-1")]
    [InlineData("serve", "--region", "vienna")]
    public Task Anything_else_is_refused(params string[] args) => Assert.ThrowsAsync<UsageException>(() => Parse(args));

    private static Task<Arguments> Parse(params string[] args) => Arguments.ParseAsync(args, key => Task.FromResult(key == "austria" ? Austria : null));
}
