using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Catalog;
using Npgsql;
using NpgsqlTypes;

namespace Gkp.Platform.Importing;

/// <summary>
/// Finds the places that the records in the temporary table <c>arrival</c> describe, and writes for each of them
/// to the temporary table <c>verdict</c> what becomes of it.
/// </summary>
/// <remarks>
/// The records are taken tile by tile with all places around, so that neither the number of queries nor the memory
/// depends on the size of the import.
/// </remarks>
public sealed class RecordMatching(CatalogEngine engine, Reference reference)
{
    /// <summary>Degrees. Large enough that few places are read for several tiles, small enough for one call of the engine.</summary>
    private const double Tile = 0.02;

    /// <summary>The engine measures on a sphere, the database on an ellipsoid.</summary>
    private const double Tolerance = 1.01;

    internal async Task Match(CatalogChange change, string source, long batch)
    {
        var (connection, cancellationToken) = (change.Connection, change.CancellationToken);

        // At most one record of a source is linked to a place without a person. Two records of one source are two places
        // for it. Whether that is true is seen from the places, see DuplicatePlaces.
        await connection.Execute("create temporary table taken (place_id uuid primary key) on commit drop", cancellationToken);
        await connection.ExecuteLong("""
            insert into taken
            select distinct coalesce(p.merged_into, p.id) from catalog.record r join catalog.place p on p.id = r.place_id
            where r.source_key = $1 and r.superseded_revision is null and r.missing_since is null
            """, cancellationToken, source);
        await connection.ExecuteLong("analyze taken, arrival", cancellationToken);

        var tiles = await connection.QueryLong($"""
            select tile_x, tile_y, min(lon), min(lat), max(lon), max(lat) from arrival group by tile_x, tile_y order by tile_x, tile_y
            """, row => new Area(row.GetInt32(0), row.GetInt32(1), row.GetDouble(2), row.GetDouble(3), row.GetDouble(4), row.GetDouble(5)), cancellationToken);
        var links = new List<Verdict>();
        foreach (var tile in tiles)
        {
            var verdicts = await Match(change, batch, tile);
            // Whether a link stands depends on the records of all tiles.
            links.AddRange(verdicts.Where(v => v.Kind == Verdict.Matched));
            await Copy(connection, verdicts.Where(v => v.Kind != Verdict.Matched), cancellationToken);
        }

        var accepted = engine.Accept(links.Select(l => l.Evidence.Single(e => e.Id == l.Place.ToString())));
        await Copy(connection, links.Zip(accepted, (link, stands) => stands ? link : New(change, link.Record, Verdict.Review,
            [.. link.Evidence.Select(e => e.Id == link.Place.ToString() ? e with { Reasons = [.. e.Reasons, "several_records"] } : e)])),
            cancellationToken);
        await connection.ExecuteLong("analyze verdict", cancellationToken);
    }

    /// <summary>What comes in and what comes out. The evidence is that of the engine.</summary>
    internal const string Tables = """
        create temporary table arrival (
          external_id text primary key, lat float8 not null, lon float8 not null, tile_x int not null, tile_y int not null,
          -- Belongs to a place already, and a person decides whether it still does. Only proposes other places.
          in_doubt boolean not null) on commit drop;
        create index on arrival (tile_x, tile_y);
        create temporary table verdict (external_id text primary key, kind text not null, place_id uuid, evidence jsonb not null) on commit drop;
        """;

    /// <summary>The columns of <c>arrival</c> after the identifier, for the claims of a table.</summary>
    internal static string ArrivalColumns(string table) => $$"""
        ({{table}}.claims #>> '{position,lat}')::float8, ({{table}}.claims #>> '{position,lon}')::float8,
        floor(({{table}}.claims #>> '{position,lon}')::float8 / {{Tile.ToString(System.Globalization.CultureInfo.InvariantCulture)}})::int,
        floor(({{table}}.claims #>> '{position,lat}')::float8 / {{Tile.ToString(System.Globalization.CultureInfo.InvariantCulture)}})::int
        """;

    private async Task<List<Verdict>> Match(CatalogChange change, long batch, Area tile)
    {
        // Withdrawn places count too. Otherwise the import would bring back what a person took out of the catalog.
        // Each half has an index of its own.
        var places = await change.Connection.QueryLong($"""
            with here as (select st_makeenvelope($1, $2, $3, $4, 4326)::geography as area),
            near as (
              select p.* from here join catalog.place p on st_dwithin(p.position, here.area, $5) where p.merged_into is null and not p.withdrawn
              union all
              select p.* from here join catalog.place p on st_dwithin(p.position, here.area, $5) where p.merged_into is null and p.withdrawn)
            select p.id, {PlaceDescriptions.OfFacts}
            from near p where not exists (select from taken t where t.place_id = p.id)
            """, row => PlaceDescriptions.Read(row, 1, reference, row.GetGuid(0).ToString()), change.CancellationToken,
            // An area needs an extent, also around a single record.
            tile.West - 0.0001, Math.Max(tile.South - 0.0001, -90), tile.East + 0.0001, Math.Min(tile.North + 0.0001, 90),
            AreaMatchRequest.MaxMetres * Tolerance);

        if (places.Count == 0)
        {
            // Nothing to compare with, as everywhere in the first import of a region.
            return await change.Connection.QueryLong(
                "select external_id, in_doubt from arrival where tile_x = $1 and tile_y = $2",
                row => row.GetBoolean(1) ? Doubt(row.GetString(0), []) : New(change, row.GetString(0), Verdict.Created, []),
                change.CancellationToken, tile.X, tile.Y);
        }

        var records = await change.Connection.QueryLong($"""
            select a.external_id, a.in_doubt, {PlaceDescriptions.OfClaims("b")}
            from arrival a join catalog.batch_record b on b.batch_id = $3 and b.external_id = a.external_id
            where a.tile_x = $1 and a.tile_y = $2
            """, row => (Id: row.GetString(0), InDoubt: row.GetBoolean(1), Description: PlaceDescriptions.Read(row, 2, reference)),
            change.CancellationToken, tile.X, tile.Y, batch);
        return [.. records.Zip(engine.Match(new AreaMatchRequest([.. records.Select(r => r.Description)], places)), (record, decision) =>
            record.InDoubt ? Doubt(record.Id, decision.Evidence)
            : decision.Outcome == MatchOutcome.Same ? new(record.Id, Verdict.Matched, Guid.Parse(decision.Id!), decision.Evidence)
            : New(change, record.Id, decision.Outcome == MatchOutcome.New ? Verdict.Created : Verdict.Review, decision.Evidence))];
    }

    private static Verdict Doubt(string record, IReadOnlyList<MatchEvidence> evidence) => new(record, Verdict.InDoubt, null, evidence);

    private static Verdict New(CatalogChange change, string record, string kind, IReadOnlyList<MatchEvidence> evidence)
    {
        var place = Guid.CreateVersion7(change.Now);
        change.Affect(place);
        return new(record, kind, place, evidence);
    }

    private static async Task Copy(NpgsqlConnection connection, IEnumerable<Verdict> verdicts, CancellationToken cancellationToken)
    {
        await using var writer = await connection.BeginBinaryImportAsync(
            "copy verdict (external_id, kind, place_id, evidence) from stdin (format binary)", cancellationToken);
        writer.Timeout = TimeSpan.Zero;
        foreach (var verdict in verdicts)
        {
            await writer.StartRowAsync(cancellationToken);
            await writer.WriteAsync(verdict.Record, NpgsqlDbType.Text, cancellationToken);
            await writer.WriteAsync(verdict.Kind, NpgsqlDbType.Text, cancellationToken);
            if (verdict.Place is { } place)
            {
                await writer.WriteAsync(place, NpgsqlDbType.Uuid, cancellationToken);
            }
            else
            {
                await writer.WriteNullAsync(cancellationToken);
            }

            await writer.WriteAsync(JsonSerializer.Serialize(verdict.Evidence, CatalogEngine.Json), NpgsqlDbType.Jsonb, cancellationToken);
        }

        await writer.CompleteAsync(cancellationToken);
    }

    private sealed record Area(int X, int Y, double West, double South, double East, double North);

    /// <param name="Place">Null only for <see cref="InDoubt"/>.</param>
    private sealed record Verdict(string Record, string Kind, Guid? Place, IReadOnlyList<MatchEvidence> Evidence)
    {
        public const string Created = "created";
        public const string Matched = "matched";

        /// <summary>A place of its own as well, and the question whether it is one of the others.</summary>
        public const string Review = "review";

        /// <summary>The record has a place, and a person decides whether it still describes that one.</summary>
        public const string InDoubt = "in_doubt";
    }
}
