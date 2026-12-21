using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gkp.Import;

/// <summary>An area in degrees.</summary>
internal sealed record Bounds(double West, double South, double East, double North)
{
    internal bool Contain(Position position) =>
        position.Lon >= West && position.Lon <= East && position.Lat >= South && position.Lat <= North;
}

/// <param name="Release">A version such as <c>2026-01-31.0</c>, or <c>latest</c>.</param>
internal sealed partial record Arguments(string Region, Bounds Bounds, string Release)
{
    internal const string Latest = "latest";

    internal const string Usage = """
        Usage: Gkp.Import overture --region <name> [--bbox west,south,east,north] [--release latest|<version>]

        Delivers the places of Overture Maps in a region into the schema "intake". Nothing is published by it.

          --region   A name of regions.json, or any other name together with --bbox
          --bbox     The area of the region in degrees
          --release  The Overture release, by default the latest

        GKP_IMPORT_CONNECTION holds the connection string of PostgreSQL.
        """;

    internal static Arguments Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0 || args[0] != "overture")
        {
            throw new UsageException("The first argument is the source: overture.");
        }

        var options = new Dictionary<string, string>();
        for (var i = 1; i < args.Count; i += 2)
        {
            if (args[i] is not ("--region" or "--bbox" or "--release"))
            {
                throw new UsageException($"Unknown option: {args[i]}");
            }

            if (i + 1 == args.Count || !options.TryAdd(args[i], args[i + 1]))
            {
                throw new UsageException($"{args[i]} needs exactly one value.");
            }
        }

        if (!options.TryGetValue("--region", out var region) || !RegionName().IsMatch(region))
        {
            throw new UsageException("--region needs a name of lower-case letters, digits and hyphens.");
        }

        var release = options.GetValueOrDefault("--release", Latest);
        if (release != Latest && !ReleaseVersion().IsMatch(release))
        {
            throw new UsageException("--release is 'latest' or a version such as 2026-01-31.0.");
        }

        var bounds = options.TryGetValue("--bbox", out var bbox) ? ParseBounds(bbox) : KnownBounds(region);
        return new Arguments(region, bounds, release);
    }

    private static Bounds ParseBounds(string text)
    {
        var parts = text.Split(',');
        var values = new double[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts.Length != 4 || !double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]))
            {
                throw new UsageException("--bbox needs four numbers: west,south,east,north.");
            }
        }

        var bounds = new Bounds(values[0], values[1], values[2], values[3]);
        return bounds is { West: >= -180, South: >= -90, East: <= 180, North: <= 90 } && bounds.West < bounds.East && bounds.South < bounds.North
            ? bounds
            : throw new UsageException("--bbox needs west < east and south < north, in degrees.");
    }

    private static Bounds KnownBounds(string region)
    {
        using var file = typeof(Arguments).Assembly.GetManifestResourceStream("regions.json")!;
        var regions = JsonSerializer.Deserialize<Dictionary<string, double[]>>(file)!;
        return regions.TryGetValue(region, out var known)
            ? new Bounds(known[0], known[1], known[2], known[3])
            : throw new UsageException($"The region '{region}' needs --bbox. Without it: {string.Join(", ", regions.Keys)}.");
    }

    [GeneratedRegex("^[a-z][a-z0-9-]*$")]
    private static partial Regex RegionName();

    // The version becomes part of the address of the files.
    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}\.\d+$")]
    private static partial Regex ReleaseVersion();
}

internal sealed class UsageException(string message) : Exception(message);
