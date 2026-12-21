namespace Gkp.Import.Tests;

public sealed class ArgumentsTests
{
    [Fact]
    public void A_known_region_needs_nothing_else() =>
        Assert.Equal(new Arguments("vienna", new Bounds(16.18, 48.11, 16.58, 48.33), "latest"), Arguments.Parse(["overture", "--region", "vienna"]));

    [Fact]
    public void Any_region_can_be_given_with_its_area() =>
        Assert.Equal(
            new Arguments("somewhere", new Bounds(-1.5, -2, 3, 4.25), "2026-01-31.0"),
            Arguments.Parse(["overture", "--region", "somewhere", "--bbox", "-1.5,-2,3,4.25", "--release", "2026-01-31.0"]));

    [Theory]
    [InlineData()]
    [InlineData("other", "--region", "vienna")]
    [InlineData("overture")]
    [InlineData("overture", "--region")]
    [InlineData("overture", "--region", "unknown")]
    [InlineData("overture", "--region", "vienna", "--region", "london")]
    [InlineData("overture", "--region", "vienna", "--force", "yes")]
    [InlineData("overture", "--region", "vienna", "--release", "../other")]
    [InlineData("overture", "--region", "x", "--bbox", "1,2,3")]
    [InlineData("overture", "--region", "x", "--bbox", "1,2,3,4,5")]
    [InlineData("overture", "--region", "x", "--bbox", "3,2,1,4")]
    [InlineData("overture", "--region", "x", "--bbox", "1,2,NaN,4")]
    [InlineData("overture", "--region", "x", "--bbox", "1,2,3,400")]
    public void Anything_else_is_refused(params string[] args) => Assert.Throws<UsageException>(() => Arguments.Parse(args));
}
