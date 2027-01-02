using System.Text.Json;
using Npgsql;

namespace Gkp.Import.Tests;

public sealed class RegionIndexTests(Database database) : IClassFixture<Database>
{
    [Fact]
    public void Each_country_is_offered_once_and_a_very_large_one_in_parts()
    {
        var regions = RegionIndex.Parse(Index(
            Region("europe", null), Region("north-america", null),
            Region("dach", "europe"), Region("austria", "europe", "AT"), Region("germany", "europe", "DE"), Region("bayern", "germany"),
            Region("us", "north-america", "US"), Region("us-south", "us"), Region("us/florida", "us"),
            Region("malaysia-singapore-brunei", "europe", "MY", "SG", "BN"), Region("azores", "europe")));

        Assert.Equal(
            ["austria AT False AT", "germany DE False DE", "us-florida US True US", "malaysia-singapore-brunei MY,SG,BN False ", "azores  False "],
            regions.Select(r => $"{r.Key} {string.Join(',', r.Countries)} {r.IsPart} {r.Source.Country}"));
        Assert.Equal(new Region(null, "https://regions.example/us/florida.poly", "US", "https://regions.example/us/florida.pbf"), regions[2].Source);
    }

    [Fact]
    public void A_region_without_an_extract_is_not_offered()
    {
        var yukon = new { type = "Feature", properties = new { id = "yukon", name = "Yukon", parent = "canada", urls = new { poly = "https://regions.example/yukon.poly" } } };

        Assert.Equal(
            ["alberta"],
            RegionIndex.Parse(Index(Region("north-america", null), Region("canada", "north-america", "CA"), yukon, Region("alberta", "canada"))).Select(r => r.Key));
    }

    [Fact]
    public async Task A_new_list_replaces_the_old_one()
    {
        await using var connection = new NpgsqlConnection(database.Importer);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        var regions = RegionIndex.Parse(Index(Region("europe", null), Region("austria", "europe", "AT"), Region("italy", "europe", "IT")));

        await RegionIndex.StoreAsync(connection, regions, TestContext.Current.CancellationToken);
        await RegionIndex.StoreAsync(connection, [regions[0]], TestContext.Current.CancellationToken);

        Assert.Equal(
            "austria austria {AT} false MULTIPOLYGON(((10 50,11 50,11 51,10 50)))",
            await database.ReadAsync<string>("select string_agg(concat_ws(' ', key, name, countries::text, part::text, st_astext(area)), ', ') from intake.region"));
    }

    private static string Index(params object[] features) => JsonSerializer.Serialize(new { type = "FeatureCollection", features });

    private static object Region(string id, string? parent, params string[] countries)
    {
        var properties = new Dictionary<string, object>
        {
            ["id"] = id,
            ["name"] = id,
            ["urls"] = new { poly = $"https://regions.example/{id}.poly", pbf = $"https://regions.example/{id}.pbf" },
        };
        if (parent is not null)
        {
            properties["parent"] = parent;
        }

        if (countries.Length > 0)
        {
            properties["iso3166-1:alpha2"] = countries;
        }

        double[][] ring = [[10, 50], [11, 50], [11, 51], [10, 50]];
        return new { type = "Feature", properties, geometry = new { type = "MultiPolygon", coordinates = new[] { new[] { ring } } } };
    }
}
