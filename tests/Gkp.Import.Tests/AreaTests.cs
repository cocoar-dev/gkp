namespace Gkp.Import.Tests;

public sealed class AreaTests
{
    /// <summary>The lower left half of <see cref="Files.Area"/>.</summary>
    internal const string Triangle = """
        example
        1
           1.000000E+01   5.000000E+01
           1.100000E+01   5.000000E+01
           1.000000E+01   5.100000E+01
        END
        END

        """;

    [Theory]
    [InlineData(50.2, 10.2, true)]
    [InlineData(50.8, 10.8, false)]
    [InlineData(50.2, 9.9, false)]
    [InlineData(50.2, 11.1, false)]
    public void Only_what_lies_within_the_border_belongs_to_it(double lat, double lon, bool expected)
    {
        var area = Area.Parse(Triangle);

        Assert.Equal(Files.Area, area.Bounds);
        Assert.Equal(expected, area.Contain(new Position(lat, lon)));
    }

    [Fact]
    public void A_border_can_have_several_parts()
    {
        var area = Area.Parse("islands\n1\n1 1\n2 1\n1 2\nEND\n2\n5 5\n6 5\n5 6\nEND\nEND");

        Assert.True(area.Contain(new Position(1.2, 1.2)));
        Assert.True(area.Contain(new Position(5.2, 5.2)));
        Assert.False(area.Contain(new Position(3, 3)));
        Assert.Equal("MULTIPOLYGON(((1 1,2 1,1 2,1 1)),((5 5,6 5,5 6,5 5)))", area.WellKnownText);
    }

    [Fact]
    public void Bounds_are_a_rectangle() =>
        Assert.Equal("MULTIPOLYGON(((10 50,10 51,11 51,11 50,10 50)))", new Area(Files.Area).WellKnownText);

    [Theory]
    [InlineData("")]
    [InlineData("<html>Not found</html>")]
    [InlineData("broken off\n1\n1 1\n2 1\n1 2\nEND")]
    [InlineData("broken off\n1\n1 1\n2 1\n1 2")]
    [InlineData("no area\n1\n1 1\n2 1\nEND\nEND")]
    [InlineData("no point\n1\n1 1\n2 1\n1 x\nEND\nEND")]
    [InlineData("hole\n1\n1 1\n9 1\n1 9\nEND\n!2\n2 2\n3 2\n2 3\nEND\nEND")]
    public void A_border_that_is_not_understood_is_refused(string border) => Assert.Throws<InvalidDataException>(() => Area.Parse(border));
}
