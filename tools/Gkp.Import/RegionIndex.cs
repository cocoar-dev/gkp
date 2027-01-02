using System.Text.Json;
using Npgsql;

namespace Gkp.Import;

/// <param name="Countries">ISO 3166-1. Empty when nobody gave the region a code.</param>
/// <param name="IsPart">Such as a state. Otherwise it is a whole country.</param>
/// <param name="Shape">Its border as GeoJSON, for a map. What is delivered is cut along the border that <see cref="Source"/> names.</param>
internal sealed record IndexedRegion(string Key, string Name, IReadOnlyList<string> Countries, bool IsPart, string Shape, Region Source);

/// <summary>
/// The countries of the world, and the parts of the very large ones, for which Geofabrik has an extract of OpenStreetMap.
/// Each piece of land is in one of them, apart from the seams.
/// </summary>
internal static class RegionIndex
{
    private const string Address = "https://download.geofabrik.de/index-v1.json";

    /// <summary>Too large for one import, or the parts are what people call a country.</summary>
    private static readonly HashSet<string> Divided = ["australia", "brazil", "canada", "china", "india", "russia", "united-kingdom", "us"];

    /// <summary>
    /// Several regions together, and what is in another one already. South Africa has a hole for Lesotho, so both come as one.
    /// </summary>
    private static readonly HashSet<string> LeftOut =
    [
        "alps", "britain-and-ireland", "crimean-fed-district", "dach", "great-britain", "lesotho", "south-africa",
        "us-midwest", "us-northeast", "us-pacific", "us-south", "us-west",
    ];

    internal static async Task<IReadOnlyList<IndexedRegion>> DownloadAsync(CancellationToken cancellationToken = default)
    {
        using var http = Web.Client();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        return Parse(await http.GetStringAsync(Address, timeout.Token));
    }

    internal static async Task<Region?> FindAsync(string key) => (await DownloadAsync()).FirstOrDefault(region => region.Key == key)?.Source;

    internal static IReadOnlyList<IndexedRegion> Parse(string index)
    {
        using var document = JsonDocument.Parse(index);
        var all = document.RootElement.GetProperty("features").EnumerateArray()
            .ToDictionary(feature => feature.GetProperty("properties").GetProperty("id").GetString()!);
        var continents = all.Where(region => Parent(region.Value) is null).Select(region => region.Key).ToHashSet();
        var regions = new List<IndexedRegion>();
        foreach (var (id, feature) in all)
        {
            var parent = Parent(feature);
            var isPart = parent is not null && Divided.Contains(parent);
            if (Divided.Contains(id) || LeftOut.Contains(id) || parent is null || !(isPart || continents.Contains(parent)))
            {
                continue;
            }

            var properties = feature.GetProperty("properties");
            var addresses = properties.GetProperty("urls");
            if (!addresses.TryGetProperty("pbf", out var extract) || !addresses.TryGetProperty("poly", out var border))
            {
                // The list has regions without an extract.
                continue;
            }

            var countries = Countries(isPart ? all[parent] : feature);
            regions.Add(new IndexedRegion(
                id.Replace('/', '-'), properties.GetProperty("name").GetString()!, countries, isPart, feature.GetProperty("geometry").GetRawText(),
                new Region(null, border.GetString()!, countries is [var country] ? country : null, extract.GetString()!)));
        }

        return regions;
    }

    /// <summary>Replaces what the service offers.</summary>
    internal static async Task StoreAsync(NpgsqlConnection connection, IReadOnlyList<IndexedRegion> regions, CancellationToken cancellationToken)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var clear = new NpgsqlCommand("delete from intake.region", connection))
        {
            await clear.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var region in regions)
        {
            await using var insert = new NpgsqlCommand(
                """
                insert into intake.region (key, name, countries, part, area)
                values ($1, $2, $3, $4, st_multi(st_collectionextract(st_makevalid(st_setsrid(st_geomfromgeojson($5), 4326)), 3)))
                """,
                connection)
            {
                Parameters =
                {
                    new() { Value = region.Key },
                    new() { Value = region.Name },
                    new() { Value = region.Countries.ToArray() },
                    new() { Value = region.IsPart },
                    new() { Value = region.Shape },
                },
            };
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static string? Parent(JsonElement feature) =>
        feature.GetProperty("properties").TryGetProperty("parent", out var parent) ? parent.GetString() : null;

    private static string[] Countries(JsonElement feature) =>
        feature.GetProperty("properties").TryGetProperty("iso3166-1:alpha2", out var codes) ? [.. codes.EnumerateArray().Select(code => code.GetString()!)] : [];
}
