using System.Globalization;

namespace Gkp.Import;

/// <summary>What a delivery covers: a rectangle, or the land within a border.</summary>
internal sealed class Area
{
    private readonly IReadOnlyList<IReadOnlyList<Position>> _rings;

    internal Area(Bounds bounds)
    {
        Bounds = bounds;
        _rings = [];
    }

    private Area(IReadOnlyList<IReadOnlyList<Position>> rings)
    {
        _rings = rings;
        var points = rings.SelectMany(ring => ring).ToList();
        Bounds = new Bounds(points.Min(p => p.Lon), points.Min(p => p.Lat), points.Max(p => p.Lon), points.Max(p => p.Lat));
    }

    /// <summary>The rectangle around it.</summary>
    internal Bounds Bounds { get; }

    /// <summary>For PostGIS, with the longitude first.</summary>
    internal string WellKnownText
    {
        get
        {
            var (west, south, east, north) = Bounds;
            IReadOnlyList<IReadOnlyList<Position>> rings = _rings.Count > 0
                ? _rings
                : [[new(south, west), new(north, west), new(north, east), new(south, east), new(south, west)]];
            return $"MULTIPOLYGON({string.Join(',', rings.Select(ring =>
                $"(({string.Join(',', ring.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Lon} {p.Lat}")))}))"))})";
        }
    }

    internal static async Task<Area> DownloadAsync(string border)
    {
        using var http = Web.Client();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        return Parse(await http.GetStringAsync(border, timeout.Token));
    }

    /// <summary>
    /// The format of Osmosis (https://wiki.openstreetmap.org/wiki/Osmosis/Polygon_Filter_File_Format): a name, then rings
    /// with a name, their points and <c>END</c>, and a last <c>END</c>.
    /// </summary>
    internal static Area Parse(string border)
    {
        var rings = new List<IReadOnlyList<Position>>();
        List<Position>? ring = null;
        var ended = false;
        foreach (var line in border.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Skip(1))
        {
            if (ended)
            {
                throw Unreadable("Something follows its end.");
            }

            if (line == "END")
            {
                ended = ring is null;
                if (ring is not null)
                {
                    rings.Add(Close(ring));
                    ring = null;
                }
            }
            else if (ring is null)
            {
                // Without the holes the area would be too large, and claim to know what is not in it.
                ring = line.StartsWith('!') ? throw Unreadable("It has holes.") : [];
            }
            else
            {
                ring.Add(Point(line));
            }
        }

        return ended && rings.Count > 0 ? new Area(rings) : throw Unreadable("It breaks off.");
    }

    internal bool Contain(Position position) => Bounds.Contain(position) && (_rings.Count == 0 || _rings.Any(ring => IsWithin(ring, position)));

    /// <summary>A line from the point to the east crosses the ring an odd number of times.</summary>
    private static bool IsWithin(IReadOnlyList<Position> ring, Position point)
    {
        var within = false;
        for (var i = 1; i < ring.Count; i++)
        {
            var (from, to) = (ring[i - 1], ring[i]);
            if (from.Lat > point.Lat != to.Lat > point.Lat
                && point.Lon < from.Lon + ((to.Lon - from.Lon) * (point.Lat - from.Lat) / (to.Lat - from.Lat)))
            {
                within = !within;
            }
        }

        return within;
    }

    private static List<Position> Close(List<Position> ring)
    {
        if (ring.Count > 0 && ring[0] != ring[^1])
        {
            ring.Add(ring[0]);
        }

        return ring.Count >= 4 ? ring : throw Unreadable("A ring has no area.");
    }

    private static Position Point(string line) =>
        line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) is [var lon, var lat]
        && double.TryParse(lon, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && x is >= -180 and <= 180
        && double.TryParse(lat, NumberStyles.Float, CultureInfo.InvariantCulture, out var y) && y is >= -90 and <= 90
            ? new Position(y, x)
            : throw Unreadable($"'{line}' is no point.");

    private static InvalidDataException Unreadable(string reason) => new($"The border of the region is not readable. {reason}");
}
