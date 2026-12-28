namespace Gkp.Import.Tests;

public sealed class ArgumentsTests
{
    private static readonly Bounds Vienna = new(16.18, 48.11, 16.58, 48.33);

    [Fact]
    public void A_known_region_needs_nothing_else()
    {
        Assert.Equal(new Arguments("overture", "vienna", Vienna), Arguments.Parse(["overture", "--region", "vienna"]));
        Assert.Equal(new Arguments("osm", "vienna", Vienna, File: Region.Known["vienna"].Osm), Arguments.Parse(["osm", "--region", "vienna"]));
        // The extract says which items to ask for.
        Assert.Equal(new Arguments("wikidata", "vienna", Vienna, File: Region.Known["vienna"].Osm), Arguments.Parse(["wikidata", "--region", "vienna"]));
    }

    [Fact]
    public void A_country_is_read_within_its_border()
    {
        var austria = Region.Known["austria"];

        Assert.Equal(new Arguments("osm", "austria", null, File: austria.Osm, Border: austria.Border), Arguments.Parse(["osm", "--region", "austria"]));
        Assert.Equal(new Arguments("overture", "austria", Vienna), Arguments.Parse(["overture", "--region", "austria", "--bbox", "16.18,48.11,16.58,48.33"]));
    }

    [Fact]
    public void A_known_region_has_either_bounds_or_a_border() =>
        Assert.All(Region.Known.Values, region => Assert.True(region.Bounds is { Length: 4 } != region.Border is not null));

    [Fact]
    public void Any_region_can_be_given_with_its_area()
    {
        var area = new Bounds(-1.5, -2, 3, 4.25);
        Assert.Equal(
            new Arguments("overture", "somewhere", area, "2026-01-31.0"),
            Arguments.Parse(["overture", "--region", "somewhere", "--bbox", "-1.5,-2,3,4.25", "--release", "2026-01-31.0"]));
        Assert.Equal(
            new Arguments("osm", "somewhere", area, "2026-01-31", "some.osm.pbf"),
            Arguments.Parse(["osm", "--region", "somewhere", "--bbox", "-1.5,-2,3,4.25", "--release", "2026-01-31", "--file", "some.osm.pbf"]));
    }

    [Fact]
    public void The_latest_release_is_the_default() =>
        Assert.Equal(Arguments.Parse(["overture", "--region", "vienna"]), Arguments.Parse(["overture", "--region", "vienna", "--release", "latest"]));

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
    public void Anything_else_is_refused(params string[] args) => Assert.Throws<UsageException>(() => Arguments.Parse(args));
}
