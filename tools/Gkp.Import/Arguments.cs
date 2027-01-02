using System.Globalization;
using System.Text.RegularExpressions;

namespace Gkp.Import;

/// <param name="Release">The version to read. Null for the latest, or for what the file says.</param>
/// <param name="File">The extract of OpenStreetMap: a path or an address. Null for Overture. For Wikidata it says which items the places have.</param>
/// <param name="Border">The address of the border of the region, when it has no bounds.</param>
/// <param name="Country">Of the region, when it is known.</param>
/// <param name="Job">What the service asked for with this delivery. Null when a person did.</param>
internal sealed partial record Arguments(
    string Source, string Region, Bounds? Bounds, string? Release = null, string? File = null, string? Border = null, string? Country = null, long? Job = null)
{
    internal const string Overture = "overture";

    internal const string Osm = "osm";

    internal const string Wikidata = "wikidata";

    internal const string Usage = """
        Usage: Gkp.Import overture --region <name> [--bbox west,south,east,north] [--release latest|<version>]
               Gkp.Import osm      --region <name> [--bbox west,south,east,north] [--file <path or address>] [--release <date>]
               Gkp.Import wikidata --region <name> [--bbox west,south,east,north] [--file <path or address>]
               Gkp.Import serve

        Delivers the places of Overture Maps or OpenStreetMap in a region into the schema "intake", or what Wikidata says about
        those of OpenStreetMap. Nothing is published by it. "serve" stays and delivers what the service asks for.

          --region   A country or a state such as austria or us-florida, a city of regions.json, or any other name together with
                     --bbox (and --file for osm and wikidata)
          --bbox     The area of the region in degrees
          --release  overture: the release, by default the latest
                     osm: the date of the data, only needed when the file does not say it
          --file     An extract of OpenStreetMap (.osm.pbf) that covers the area, as a path or an https address

        GKP_IMPORT_CONNECTION holds the connection string of PostgreSQL.
        """;

    /// <param name="index">Finds a country or a state. Only asked for a name that nothing else explains.</param>
    internal static async Task<Arguments> ParseAsync(IReadOnlyList<string> args, Func<string, Task<Region?>> index)
    {
        if (args.Count == 0 || args[0] is not (Overture or Osm or Wikidata))
        {
            throw new UsageException("The first argument is the source: overture, osm or wikidata.");
        }

        var source = args[0];
        var options = new Dictionary<string, string>();
        for (var i = 1; i < args.Count; i += 2)
        {
            if ((args[i], source) is not (("--region" or "--bbox", _) or ("--release", Overture or Osm) or ("--file", Osm or Wikidata) or ("--job", _)))
            {
                throw new UsageException($"Unknown option of {source}: {args[i]}");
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

        var job = !options.TryGetValue("--job", out var number) ? (long?)null
            : long.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id
            : throw new UsageException("--job is a number.");
        var known = Import.Region.Known.GetValueOrDefault(region) ?? (options.ContainsKey("--bbox") ? null : await index(region));
        var bounds = options.TryGetValue("--bbox", out var bbox) ? ParseBounds(bbox)
            : known is { Bounds: [var west, var south, var east, var north] } ? new Bounds(west, south, east, north)
            : known is { Border: not null } ? null
            : throw new UsageException($"The region '{region}' needs --bbox: it is no country, no state and none of {string.Join(", ", Import.Region.Known.Keys)}.");
        var border = bounds is null ? known!.Border : null;
        var release = options.GetValueOrDefault("--release");
        return source == Overture
            ? new Arguments(source, region, bounds, OvertureVersion(release), Border: border, Country: known?.Country, Job: job)
            : new Arguments(source, region, bounds, OsmDate(release), ExtractFile(options.GetValueOrDefault("--file") ?? known?.Osm), border, known?.Country, job);
    }

    private static string? OvertureVersion(string? release) =>
        release is null or "latest" ? null
        : ReleaseVersion().IsMatch(release) ? release
        : throw new UsageException("--release is 'latest' or a version such as 2026-01-31.0.");

    private static string? OsmDate(string? release) =>
        release is null || DateOnly.TryParseExact(release, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            ? release
            : throw new UsageException("--release is the date of the data, such as 2026-01-31.");

    private static string ExtractFile(string? file) =>
        string.IsNullOrWhiteSpace(file) ? throw new UsageException("This region needs --file: an extract of OpenStreetMap that covers it.")
        : file.Contains("://", StringComparison.Ordinal) && !file.StartsWith("https://", StringComparison.Ordinal)
            ? throw new UsageException("--file is a path or an address that starts with https://.")
        : file;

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

    [GeneratedRegex("^[a-z][a-z0-9-]*$")]
    private static partial Regex RegionName();

    // The version becomes part of the address of the files.
    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}\.\d+$")]
    private static partial Regex ReleaseVersion();
}

internal sealed class UsageException(string message) : Exception(message);
