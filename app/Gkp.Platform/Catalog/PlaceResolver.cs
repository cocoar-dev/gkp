using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;
using Npgsql;
using NpgsqlTypes;

namespace Gkp.Platform.Catalog;

/// <summary>
/// Derives the published row of places from their entries and records, in blocks so that an import of a whole
/// region takes the same way as the correction of one name.
/// </summary>
public sealed class PlaceResolver(CatalogEngine engine, Reference reference)
{
    private const int BlockSize = 2_000;

    /// <summary>What a source says of an encyclopedia that has the place.</summary>
    private static readonly string[] Encyclopedias = ["source_wikidata", "source_wikipedia"];

    /// <summary>In how many languages an encyclopedia has an article about the place.</summary>
    internal const string SourceArticles = "source_articles";

    /// <summary>
    /// Sources in the order of preference. People on site keep OpenStreetMap by hand: it knows the kind of a place, its
    /// position and its local name better. Overture has more places and says which ones closed.
    /// </summary>
    private readonly SourcePolicy _policy = new(
        ["osm", "overture", "wikidata"], new Dictionary<string, IReadOnlyList<string>>(), reference.Categories.ToDictionary(c => c.Key, c => c.Weight),
        ["osm", "wikidata"]);

    private readonly PositionDoubts _doubts = new(engine, reference);

    // The place itself has rank 0, the places merged into it have rank 1. The lateral joins look up every place in an
    // index. In the middle of an import nobody has counted the new rows yet, and the planner would sort whole tables.
    private const string Members = """
        with asked as (select unnest($1::uuid[]) as id),
        member as (
          select id as place, id as member, 0 as rank from asked
          union all
          select asked.id, p.id, 1
          from asked cross join lateral (select id from catalog.place where merged_into = asked.id offset 0) p)
        """;

    private const string Entries = Members + """

        select m.place, m.rank, e.id, e.attribute, e.value, e.pinned, e.valid_until, e.known
        from member m cross join lateral (
          select * from catalog.entry where place_id = m.member and retracted_revision is null offset 0) e
        """;

    private const string Records = Members + """

        select m.place, m.rank, r.id, r.source_key, r.claims, r.confidence, r.superseded_revision is not null
        from member m cross join lateral (select * from catalog.record where place_id = m.member offset 0) r
        """;

    private const string Publish = """
        with changed as (
          insert into catalog.place as p (id, created_revision, revision, name, category, position, operating_status,
            facts, conflicts, curated, prominence, search_keys, search_text, confirmed, core_names)
          select id, $1, $1, name, category, st_setsrid(st_makepoint(lon, lat), 4326)::geography, operating_status,
            facts, conflicts, curated, prominence, search_keys, array_to_string(search_keys, ' '), confirmed, core_names
          from resolved
          on conflict (id) do update set
            revision = case when p.facts is distinct from excluded.facts then excluded.revision else p.revision end,
            name = excluded.name, category = excluded.category, position = excluded.position,
            operating_status = excluded.operating_status, facts = excluded.facts, conflicts = excluded.conflicts,
            curated = excluded.curated, prominence = excluded.prominence,
            search_keys = excluded.search_keys, search_text = excluded.search_text,
            confirmed = excluded.confirmed, core_names = excluded.core_names
          where (p.facts, p.prominence, p.search_keys, p.confirmed, p.core_names)
            is distinct from (excluded.facts, excluded.prominence, excluded.search_keys, excluded.confirmed, excluded.core_names)
          returning p.revision)
        select count(*)::int from changed where revision = $1
        """;

    /// <returns>The number of places whose facts changed.</returns>
    internal async Task<int> Resolve(CatalogChange change, Guid[] places)
    {
        var connection = change.Connection;
        await connection.Execute("""
            create temporary table if not exists resolved (
              id uuid not null, name text not null, category text not null, lat float8 not null, lon float8 not null,
              operating_status text not null, facts jsonb not null, conflicts text[] not null, curated boolean not null,
              prominence real not null, search_keys text[] not null, confirmed boolean not null, core_names text[] not null
            ) on commit drop
            """, change.CancellationToken);

        // What a merged place says also counts for the place it was merged into.
        var targets = await connection.QueryLong(
            "select distinct merged_into from catalog.place where id = any($1) and merged_into is not null",
            row => row.GetGuid(0), change.CancellationToken, places);
        var changed = 0;
        foreach (var block in places.Union(targets).Chunk(BlockSize))
        {
            var claims = await Load(change, block);
            var resolved = engine.Resolve(new(EngineTime.Format(change.Now), _policy, claims));
            await Copy(connection, Derive(claims, resolved), change.CancellationToken);
            changed += await connection.Scalar<int>(Publish, change.CancellationToken, change.Revision);
            await connection.Execute("truncate resolved", change.CancellationToken);
        }

        await _doubts.Judge(change, [.. places.Union(targets)]);
        return changed;
    }

    private static async Task<IReadOnlyList<PlaceClaims>> Load(CatalogChange change, Guid[] places)
    {
        var entries = places.ToDictionary(id => id, _ => new List<EntryClaim>());
        var records = places.ToDictionary(id => id, _ => new List<RecordClaims>());
        await change.Connection.Query(Entries, row =>
        {
            entries[row.GetGuid(0)].Add(new(
                row.GetGuid(2).ToString(),
                row.GetString(3),
                row.GetFieldValue<JsonElement>(4),
                row.GetBoolean(5),
                row.IsDBNull(6) ? null : EngineTime.Format(row.GetFieldValue<DateTimeOffset>(6)),
                row.GetFieldValue<JsonElement>(7).EnumerateObject()
                    .ToDictionary(k => k.Name, IReadOnlyList<JsonElement> (k) => [.. k.Value.EnumerateArray()]),
                row.GetInt32(1)));
            return true;
        }, change.CancellationToken, places);
        await change.Connection.Query(Records, row =>
        {
            // A record also keeps what is no attribute of a place, such as the category in the words of the source.
            var claims = row.GetFieldValue<JsonElement>(4).EnumerateObject().ToDictionary(claim => claim.Name, claim => claim.Value);
            records[row.GetGuid(0)].Add(new(
                row.GetInt64(2).ToString(),
                row.GetString(3),
                claims.Where(claim => Attributes.All.Contains(claim.Key)).ToDictionary(),
                row.IsDBNull(5) ? null : row.GetFloat(5),
                row.GetInt32(1),
                row.GetBoolean(6),
                Encyclopedias.Any(claims.ContainsKey),
                claims.TryGetValue(SourceArticles, out var articles) ? articles.GetInt32() : 0));
            return true;
        }, change.CancellationToken, places);
        return [.. places.Select(id => new PlaceClaims(id.ToString(), entries[id], records[id]))];
    }

    private List<PlaceRow> Derive(IReadOnlyList<PlaceClaims> claims, IReadOnlyList<ResolvedPlace> resolved)
    {
        var rows = new List<PlaceRow>(resolved.Count);
        var names = new List<IReadOnlyList<string>>(resolved.Count);
        foreach (var (place, (_, facts, prominence, confirmed)) in claims.Zip(resolved))
        {
            RequireLasting(place, facts);
            var name = facts[Attributes.Name].Value.GetString()!;
            var category = facts[Attributes.Category].Value.GetString()!;
            var position = facts[Attributes.Position].Value;
            var status = facts.GetValueOrDefault(Attributes.OperatingStatus)?.Value.GetString() ?? "unknown";
            rows.Add(new(
                Guid.Parse(place.Id), name, category,
                position.GetProperty("lat").GetDouble(), position.GetProperty("lon").GetDouble(),
                status, JsonSerializer.Serialize(facts, CatalogEngine.Json),
                [.. facts.Where(f => f.Value.State == Gkp.Engine.FactState.Conflicting).Select(f => f.Key).Order(StringComparer.Ordinal)],
                facts.Values.Any(f => f.Origin.Entry is not null),
                (float)prominence,
                confirmed,
                Part(facts, "locality")));
            names.Add([name, .. Said(facts, Attributes.Aliases).SelectMany(a => a.EnumerateArray()).Concat(Said(facts, Attributes.Name)).Select(n => n.GetString()!)]);
        }

        foreach (var (row, keys) in rows.Zip(engine.Keys(names)))
        {
            row.SearchKeys = [.. keys];
        }

        var compared = rows.Zip(names, resolved).Where(r => _doubts.ComparesNames(r.First.Category, r.First.Confirmed, Part(r.Third.Facts, "street") is not null)).ToList();
        foreach (var (row, called) in compared.Zip(engine.Called([.. compared.Select(r => new CalledRequest(r.Second, r.First.Locality is { } town ? [town] : []))]),
            (r, called) => (r.First, called)))
        {
            row.CoreNames = [.. called];
        }

        return rows;
    }

    /// <summary>A part of the address, or null.</summary>
    private static string? Part(IReadOnlyDictionary<string, ResolvedFact> facts, string part) =>
        facts.TryGetValue(Attributes.Address, out var address) && address.Value.TryGetProperty(part, out var text) ? text.GetString() : null;

    /// <summary>The published value and those that differ from it: whoever knows a place by the name another source has finds it too.</summary>
    private static IEnumerable<JsonElement> Said(IReadOnlyDictionary<string, ResolvedFact> facts, string attribute) =>
        facts.TryGetValue(attribute, out var fact) ? [fact.Value, .. (fact.Alternatives ?? []).Select(a => a.Value)] : [];

    /// <summary>
    /// Refuses a place without name, category or position, also when only an entry that expires says it:
    /// nobody could be told when that day comes.
    /// </summary>
    private static void RequireLasting(PlaceClaims place, IReadOnlyDictionary<string, ResolvedFact> facts)
    {
        foreach (var attribute in Attributes.Required)
        {
            if (!facts.ContainsKey(attribute))
            {
                throw ProblemException.Conflict($"Place {place.Id} would have no {attribute}.");
            }

            if (!place.Entries.Any(e => e.Attribute == attribute && e.ValidUntil is null)
                && !place.Records.Any(r => r.Claims.TryGetValue(attribute, out var claim) && claim.ValueKind != JsonValueKind.Null))
            {
                throw ProblemException.Conflict($"Place {place.Id} would have no {attribute} once the entry expires.");
            }
        }
    }

    private static async Task Copy(NpgsqlConnection connection, List<PlaceRow> rows, CancellationToken cancellationToken)
    {
        await using var writer = await connection.BeginBinaryImportAsync("""
            copy resolved (id, name, category, lat, lon, operating_status, facts, conflicts, curated, prominence, search_keys, confirmed, core_names)
            from stdin (format binary)
            """, cancellationToken);
        foreach (var row in rows)
        {
            await writer.StartRowAsync(cancellationToken);
            await writer.WriteAsync(row.Id, NpgsqlDbType.Uuid, cancellationToken);
            await writer.WriteAsync(row.Name, NpgsqlDbType.Text, cancellationToken);
            await writer.WriteAsync(row.Category, NpgsqlDbType.Text, cancellationToken);
            await writer.WriteAsync(row.Lat, NpgsqlDbType.Double, cancellationToken);
            await writer.WriteAsync(row.Lon, NpgsqlDbType.Double, cancellationToken);
            await writer.WriteAsync(row.OperatingStatus, NpgsqlDbType.Text, cancellationToken);
            await writer.WriteAsync(row.Facts, NpgsqlDbType.Jsonb, cancellationToken);
            await writer.WriteAsync(row.Conflicts, NpgsqlDbType.Array | NpgsqlDbType.Text, cancellationToken);
            await writer.WriteAsync(row.Curated, NpgsqlDbType.Boolean, cancellationToken);
            await writer.WriteAsync(row.Prominence, NpgsqlDbType.Real, cancellationToken);
            await writer.WriteAsync(row.SearchKeys, NpgsqlDbType.Array | NpgsqlDbType.Text, cancellationToken);
            await writer.WriteAsync(row.Confirmed, NpgsqlDbType.Boolean, cancellationToken);
            await writer.WriteAsync(row.CoreNames, NpgsqlDbType.Array | NpgsqlDbType.Text, cancellationToken);
        }

        await writer.CompleteAsync(cancellationToken);
    }

    private sealed record PlaceRow(
        Guid Id, string Name, string Category, double Lat, double Lon, string OperatingStatus,
        string Facts, string[] Conflicts, bool Curated, float Prominence, bool Confirmed, string? Locality)
    {
        public string[] SearchKeys { get; set; } = [];

        public string[] CoreNames { get; set; } = [];
    }
}
