using System.Text.Json;

namespace Gkp.Import;

/// <summary>An area in degrees.</summary>
internal sealed record Bounds(double West, double South, double East, double North)
{
    internal bool Contain(Position position) =>
        position.Lon >= West && position.Lon <= East && position.Lat >= South && position.Lat <= North;
}

/// <summary>Where a region is and where its data are. <c>regions.json</c> has cities, and <see cref="RegionIndex"/> the countries of the world.</summary>
/// <param name="Bounds">West, south, east and north in degrees. Null for a region with a border.</param>
/// <param name="Border">The address of the border the extract was cut out along.</param>
/// <param name="Country">Says how an address is written when the source does not name the country. Null for a region with several.</param>
/// <param name="Osm">The address of an extract of OpenStreetMap that covers the whole region.</param>
internal sealed record Region(double[]? Bounds, string? Border, string? Country, string Osm)
{
    internal static IReadOnlyDictionary<string, Region> Known { get; } = Load();

    private static Dictionary<string, Region> Load()
    {
        using var file = typeof(Region).Assembly.GetManifestResourceStream("regions.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, Region>>(file, JsonSerializerOptions.Web)!;
    }
}
