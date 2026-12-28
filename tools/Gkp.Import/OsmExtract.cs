using System.Text.Json;
using DuckDB.NET.Data;

namespace Gkp.Import;

/// <summary>The places of an extract of OpenStreetMap in one area.</summary>
internal sealed class OsmExtract : ISource
{
    private readonly DuckDBConnection _connection = new("Data Source=:memory:");

    private readonly Area _area;

    private readonly string? _country;

    private readonly Dictionary<string, int> _notUnderstood = [];

    private int _nameless;

    private int _shapeless;

    private int _withHours;

    private OsmExtract(string release, Area area, string? country)
    {
        Release = release;
        _area = area;
        _country = country;
        _connection.Open();
    }

    public string Key => Arguments.Osm;

    public string Release { get; }

    internal static async Task<OsmExtract> DownloadAsync(Arguments arguments, Area area)
    {
        var country = Region.Known.GetValueOrDefault(arguments.Region)?.Country;
        if (!arguments.File!.StartsWith("https://", StringComparison.Ordinal))
        {
            return Open(arguments.File, arguments.Release, area, country);
        }

        // Read several times, so it is not read over the network.
        var path = Path.Combine(Path.GetTempPath(), $"gkp-import-{Guid.NewGuid():N}.osm.pbf");
        try
        {
            using (var http = Web.Client())
            await using (var source = await http.GetStreamAsync(arguments.File))
            await using (var target = File.Create(path))
            {
                await source.CopyToAsync(target);
            }

            return Open(path, arguments.Release, area, country);
        }
        finally
        {
            File.Delete(path);
        }
    }

    internal static OsmExtract Open(string path, string? release, Area area, string? country)
    {
        OsmFile file;
        using (var stream = File.OpenRead(path))
        {
            file = OsmFile.Read(stream);
        }

        if (file.Bounds is { } cut && !Covers(cut, area.Bounds))
        {
            throw new InvalidDataException($"The file does not cover the region. It only has {cut}. What is missing would look as if nothing were there.");
        }

        return Load(
            "ST_ReadOSM($file)", path, "install spatial; load spatial",
            release ?? file.Date ?? throw new UsageException("The file does not say the date of its data: give it with --release."), area, country);
    }

    /// <param name="objects">A table function of DuckDB over <c>$file</c> with the columns of <c>ST_ReadOSM</c>.</param>
    internal static OsmExtract Load(string objects, string file, string? setup, string release, Area area, string? country)
    {
        var extract = new OsmExtract(release, area, country);
        try
        {
            if (setup is not null)
            {
                extract.Execute(setup);
            }

            extract.Load(objects, file);
            return extract;
        }
        catch
        {
            extract.Dispose();
            throw;
        }
    }

    public IEnumerable<SourceRecord> Read()
    {
        _notUnderstood.Clear();
        _nameless = _shapeless = _withHours = 0;
        var nodes = ReadNodes();
        var outlines = ReadOutlines();

        using var command = _connection.CreateCommand();
        command.CommandText = """
            select kind, id, tags, lat, lon, refs, ref_types, count(*) over (partition by json_extract_string(tags, '$.wikipedia')) = 1
            from place
            """;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var kind = reader.GetString(0);
            var tags = new OsmTags(JsonSerializer.Deserialize<Dictionary<string, string>>(reader.GetString(2))!);
            if (tags.Category(kind) is not { } category)
            {
                continue;
            }

            var point = kind == "node"
                ? new Position(reader.GetDouble(3), reader.GetDouble(4))
                : OsmShape.PointOf(Lines(kind, reader.GetFieldValue<List<long>>(5), kind == "way" ? [] : reader.GetFieldValue<List<string>>(6)));
            if (point is not { } exact)
            {
                _shapeless++;
                continue;
            }

            // OpenStreetMap stores seven digits.
            var position = new Position(Math.Round(exact.Lat, 7), Math.Round(exact.Lon, 7));
            if (!_area.Contain(position))
            {
                continue;
            }

            if (tags.ToClaims(position, category, _country, Translate(tags.OpeningHours), reader.GetBoolean(7)) is { } claims)
            {
                yield return new SourceRecord($"{kind}/{reader.GetInt64(1)}", claims, null);
            }
            else
            {
                _nameless++;
            }
        }

        // A member may be missing: extracts are cut off at their edge.
        IReadOnlyList<Position> Points(IEnumerable<long> ids) =>
            [.. ids.Where(nodes.ContainsKey).Select(id => nodes[id])];

        IReadOnlyList<IReadOnlyList<Position>> Lines(string kind, List<long> refs, List<string> types) => kind == "way"
            ? [Points(refs)]
            : [.. refs.Zip(types).Select(member => member.Second switch
                {
                    "node" => Points([member.First]),
                    "way" when outlines.TryGetValue(member.First, out var ids) => Points(ids),
                    _ => [],
                })];
    }

    public IEnumerable<string> Report()
    {
        yield return $"{_nameless} skipped without a usable name, {_shapeless} without a position";
        yield return $"{_withHours} with opening hours, {_withHours - _notUnderstood.Values.Sum()} of them understood";
        foreach (var (reason, count) in _notUnderstood.OrderByDescending(reason => reason.Value).ThenBy(reason => reason.Key, StringComparer.Ordinal))
        {
            yield return $"  not understood: {count} {reason}";
        }
    }

    public void Dispose() => _connection.Dispose();

    /// <summary>Unknown when it is not understood, and counted.</summary>
    private Schedule? Translate(string? openingHours)
    {
        if (string.IsNullOrWhiteSpace(openingHours))
        {
            return null;
        }

        _withHours++;
        try
        {
            return OsmHours.Translate(openingHours);
        }
        catch (NotUnderstoodException exception)
        {
            _notUnderstood[exception.Message] = _notUnderstood.GetValueOrDefault(exception.Message) + 1;
            return null;
        }
    }

    /// <summary>
    /// Ways only name their nodes, and relations their members, without a position. So the file is read three times:
    /// for the places, for the ways of relations, and for the nodes of both.
    /// </summary>
    private void Load(string objects, string file)
    {
        Execute(
            $"""
            create temp table place as
            select kind::varchar as kind, id, to_json(tags)::varchar as tags, lat, lon, refs, ref_types::varchar[] as ref_types
            from {objects}
            where map_contains(tags, 'name')
              and list_has_any(
                flatten(list_transform(map_entries(tags), lambda tag: list_transform(string_split(tag.value, ';'), lambda value: tag.key || '=' || trim(value)))),
                from_json($visitable, '["varchar"]'))
              and (kind in ('node', 'way') or (kind = 'relation' and tags['type'] in ('multipolygon', 'boundary', 'site')))
            """,
            new("file", file), new("visitable", JsonSerializer.Serialize(OsmTags.Visitable)));
        Execute(
            $"""
            create temp table outline as
            select id, refs from {objects}
            where kind = 'way' and id in (
              select member.id from (select unnest(list_zip(refs, ref_types)) as pair from place where kind = 'relation')
              cross join lateral (select pair[1] as id, pair[2] as type) as member
              where member.type = 'way')
            """,
            new DuckDBParameter("file", file));
        Execute(
            $"""
            create temp table point as
            select id, lat, lon from {objects}
            where kind = 'node' and id in (
              select unnest(refs) from place where kind = 'way'
              union select unnest(refs) from outline
              union select pair[1] from (select unnest(list_zip(refs, ref_types)) as pair from place where kind = 'relation') where pair[2] = 'node')
            """,
            new DuckDBParameter("file", file));
    }

    private Dictionary<long, Position> ReadNodes()
    {
        var nodes = new Dictionary<long, Position>();
        using var command = _connection.CreateCommand();
        command.CommandText = "select id, lat, lon from point";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            nodes[reader.GetInt64(0)] = new Position(reader.GetDouble(1), reader.GetDouble(2));
        }

        return nodes;
    }

    private Dictionary<long, List<long>> ReadOutlines()
    {
        var outlines = new Dictionary<long, List<long>>();
        using var command = _connection.CreateCommand();
        command.CommandText = "select id, refs from outline";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            outlines[reader.GetInt64(0)] = reader.GetFieldValue<List<long>>(1);
        }

        return outlines;
    }

    private void Execute(string sql, params DuckDBParameter[] parameters)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        foreach (var parameter in parameters)
        {
            command.Parameters.Add(parameter);
        }

        command.ExecuteNonQuery();
    }

    private static bool Covers(Bounds outer, Bounds inner)
    {
        // About a metre: files with a border round more than the extracts cut out along it.
        const double Tolerance = 1e-5;
        return outer.West <= inner.West + Tolerance && outer.South <= inner.South + Tolerance
            && outer.East >= inner.East - Tolerance && outer.North >= inner.North - Tolerance;
    }
}
