using System.Buffers.Binary;
using System.Text.Json;
using DuckDB.NET.Data;

namespace Gkp.Import;

/// <summary>The places of one Overture release in one area, copied out of the files of the release.</summary>
internal sealed class OvertureRelease : ISource
{
    private const string Catalog = "https://stac.overturemaps.org/catalog.json";

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private readonly DuckDBConnection _connection = new("Data Source=:memory:");

    private readonly Bounds _bounds;

    private int _skipped;

    private OvertureRelease(string release, Bounds bounds)
    {
        Release = release;
        _bounds = bounds;
        _connection.Open();
    }

    public string Key => Arguments.Overture;

    public string Release { get; }

    internal static async Task<string> FindLatestAsync()
    {
        using var http = Web.Client();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var catalog = JsonDocument.Parse(await http.GetStringAsync(Catalog, timeout.Token));
        return catalog.RootElement.GetProperty("latest").GetString()!;
    }

    internal static OvertureRelease Download(string release, Bounds bounds)
    {
        var places = new OvertureRelease(release, bounds);
        try
        {
            places.Execute("install httpfs; load httpfs; set s3_region = 'us-west-2'");
            places.Load($"s3://overturemaps-us-west-2/release/{release}/theme=places/type=place/*");
            return places;
        }
        catch
        {
            places.Dispose();
            throw;
        }
    }

    internal static OvertureRelease Open(string files, string release, Bounds bounds)
    {
        var places = new OvertureRelease(release, bounds);
        places.Load(files);
        return places;
    }

    public IEnumerable<SourceRecord> Read()
    {
        _skipped = 0;
        using var command = _connection.CreateCommand();
        command.CommandText = "select id, point, confidence, claims from place";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var id = reader.GetString(0);
            using var point = reader.GetStream(1);
            var position = ReadPoint(id, point);

            // The boxes in the files are rounded outwards and only narrow down what is read.
            if (!_bounds.Contain(position))
            {
                continue;
            }

            var place = JsonSerializer.Deserialize<OverturePlace>(reader.GetString(3), Json)!;
            if (place.ToClaims(position) is { } claims)
            {
                yield return new SourceRecord(id, claims, reader.IsDBNull(2) ? null : reader.GetDouble(2));
            }
            else
            {
                _skipped++;
            }
        }
    }

    public IEnumerable<string> Report() => [$"{_skipped} skipped without a usable name"];

    public void Dispose() => _connection.Dispose();

    private void Load(string files)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = """
            create temp table place as
            select id, st_aswkb(geometry) as point, confidence,
              to_json({
                names: names, taxonomy: taxonomy, addresses: addresses, websites: websites, emails: emails, phones: phones,
                operating_status: operating_status, sources: sources
              })::varchar as claims
            from read_parquet($files, hive_partitioning = false)
            where bbox.xmax >= $west and bbox.xmin <= $east and bbox.ymax >= $south and bbox.ymin <= $north
            """;
        command.Parameters.Add(new DuckDBParameter("files", files));
        command.Parameters.Add(new DuckDBParameter("west", _bounds.West));
        command.Parameters.Add(new DuckDBParameter("south", _bounds.South));
        command.Parameters.Add(new DuckDBParameter("east", _bounds.East));
        command.Parameters.Add(new DuckDBParameter("north", _bounds.North));
        command.ExecuteNonQuery();
    }

    private void Execute(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>Well-known binary: byte order, type, then x and y.</summary>
    private static Position ReadPoint(string id, Stream stream)
    {
        Span<byte> wkb = stackalloc byte[21];
        if (stream.Length != wkb.Length || stream.ReadAtLeast(wkb, wkb.Length) != wkb.Length
            || wkb[0] != 1 || BinaryPrimitives.ReadUInt32LittleEndian(wkb[1..]) != 1)
        {
            throw new InvalidDataException($"The geometry of {id} is not a point.");
        }

        return new Position(BinaryPrimitives.ReadDoubleLittleEndian(wkb[13..]), BinaryPrimitives.ReadDoubleLittleEndian(wkb[5..]));
    }
}
