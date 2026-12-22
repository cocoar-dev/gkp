namespace Gkp.Import;

/// <summary>One point for a way or a relation.</summary>
internal static class OsmShape
{
    /// <summary>
    /// The middle of the box around an area when it is inside the area. Otherwise the middle of the widest part of the
    /// area at that latitude. For everything that is no area, the point nearest to the middle of the box.
    /// </summary>
    /// <param name="lines">
    /// The outlines in any order and in any pieces. Holes count as outlines too: a point is inside when a line to it
    /// crosses the outlines an odd number of times.
    /// </param>
    internal static Position? PointOf(IReadOnlyList<IReadOnlyList<Position>> lines)
    {
        var points = lines.SelectMany(line => line).ToList();
        if (points.Count == 0)
        {
            return null;
        }

        var middle = new Position(
            (points.Min(point => point.Lat) + points.Max(point => point.Lat)) / 2,
            (points.Min(point => point.Lon) + points.Max(point => point.Lon)) / 2);
        return InArea(lines, middle) ?? points.MinBy(point => Distance(point, middle));
    }

    private static Position? InArea(IReadOnlyList<IReadOnlyList<Position>> lines, Position middle)
    {
        // The outlines are closed when every end of a piece is the end of an even number of pieces.
        var isClosed = lines.Where(line => line.Count > 0).SelectMany(line => new[] { line[0], line[^1] })
            .CountBy(end => end).All(end => end.Value % 2 == 0);
        if (!isClosed)
        {
            return null;
        }

        var crossings = new List<double>();
        foreach (var line in lines)
        {
            for (var i = 1; i < line.Count; i++)
            {
                var (a, b) = (line[i - 1], line[i]);
                if ((a.Lat <= middle.Lat) != (b.Lat <= middle.Lat))
                {
                    crossings.Add(a.Lon + ((middle.Lat - a.Lat) / (b.Lat - a.Lat) * (b.Lon - a.Lon)));
                }
            }
        }

        crossings.Sort();
        var parts = crossings.Chunk(2).Where(part => part.Length == 2).ToList();
        return parts.Count == 0 ? null
            : parts.Exists(part => part[0] <= middle.Lon && middle.Lon <= part[1]) ? middle
            : parts.MaxBy(part => part[1] - part[0]) is [var from, var until] ? new Position(middle.Lat, (from + until) / 2)
            : null;
    }

    private static double Distance(Position a, Position b)
    {
        var (north, east) = (a.Lat - b.Lat, (a.Lon - b.Lon) * Math.Cos(b.Lat * Math.PI / 180));
        return (north * north) + (east * east);
    }
}
