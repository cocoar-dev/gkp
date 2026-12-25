using DuckDB.NET.Data;

namespace Gkp.Import.Tests;

public sealed class OsmFileTests
{
    private static readonly DateTimeOffset Date = new(2026, 1, 31, 23, 59, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_header_says_the_date_and_the_area(bool compressed)
    {
        var bounds = new Bounds(-1.5, -2.25, 3, 4.125);

        var file = OsmFile.Read(new MemoryStream(OsmFiles.Header(Date, bounds, compressed)));

        Assert.Equal(new OsmFile("2026-01-31", bounds), file);
    }

    [Fact]
    public void The_header_need_not_say_anything() =>
        Assert.Equal(new OsmFile(null, null), OsmFile.Read(new MemoryStream(OsmFiles.Header(null, null))));

    [Theory]
    [InlineData("")]
    [InlineData("<html><body>Not found</body></html>")]
    [InlineData("\0\0\0\u0003\u000a\u00ff\u00ff")]
    public void Anything_else_is_no_extract(string content) =>
        Assert.Throws<InvalidDataException>(() => OsmFile.Read(new MemoryStream(content.Select(c => (byte)c).ToArray())));

    [Fact]
    public void A_file_must_cover_the_region_and_say_its_date()
    {
        var tooSmall = Write(OsmFiles.Header(Date, Files.Area with { East = Files.Area.East - 0.1 }));
        var undated = Write(OsmFiles.Header(null, Files.Area));
        try
        {
            Assert.Throws<InvalidDataException>(() => OsmExtract.Open(tooSmall, null, new Area(Files.Area), null));
            Assert.Throws<UsageException>(() => OsmExtract.Open(undated, null, new Area(Files.Area), null));
        }
        finally
        {
            File.Delete(tooSmall);
            File.Delete(undated);
        }
    }

    /// <summary>The only test of the spatial extension. DuckDB would download it, so it only runs where it is installed.</summary>
    [Fact]
    public void An_extract_is_read()
    {
        Assert.SkipUnless(IsSpatialInstalled(), "The spatial extension of DuckDB is not installed.");
        var path = Write([
            .. OsmFiles.Header(Date, Files.Area),
            .. OsmFiles.Triangle([(50.2, 10.2), (50.2, 10.4), (50.4, 10.3)], ("name", "Park"), ("leisure", "park"))]);
        try
        {
            using var places = OsmExtract.Open(path, null, new Area(Files.Area), null);

            var record = Assert.Single(places.Read());
            Assert.Equal("2026-01-31", places.Release);
            Assert.Equal("way/1", record.ExternalId);
            Assert.Equal("Park", record.Claims.Name);
            Assert.Equal(new Position(50.3, 10.3), record.Claims.Position);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string Write(byte[] content)
    {
        var path = Path.Combine(Path.GetTempPath(), $"gkp-import-{Guid.NewGuid():N}.osm.pbf");
        File.WriteAllBytes(path, content);
        return path;
    }

    private static bool IsSpatialInstalled()
    {
        using var connection = new DuckDBConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "select installed from duckdb_extensions() where extension_name = 'spatial'";
        return command.ExecuteScalar() is true;
    }
}
