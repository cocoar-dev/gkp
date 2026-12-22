using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Catalog;
using NpgsqlTypes;

namespace Gkp.Platform.Importing;

/// <summary>
/// Finds the places that the catalog has twice in the area of a batch. For a source two records are two places, and so the import
/// creates two places, but every source has some of them twice.
/// </summary>
/// <remarks>
/// Merges only where the engine is sure and nobody said otherwise. The rest becomes the question that a person gets anyway
/// when an import is in doubt: whether the place created for a record is one the catalog had already.
/// </remarks>
internal sealed class DuplicatePlaces(CatalogChange change, CatalogEngine engine, Reference reference)
{
    private const int BlockSize = 5_000;

    /// <summary>The engine measures on a sphere, the database on an ellipsoid.</summary>
    private const double Tolerance = 1.01;

    /// <summary>What a person said about two places, or is asked already: they are not merged and not asked about again.</summary>
    private readonly Dictionary<Guid, HashSet<Guid>> _settled = [];

    /// <summary>The places merged here, and what they were merged into at that time.</summary>
    private readonly Dictionary<Guid, Guid> _merged = [];

    /// <returns>The number of places merged into another one.</returns>
    public async Task<int> Merge(long batch)
    {
        await FindPairs(batch);
        var places = await ReadPlaces();
        await ReadSettled();

        var pairs = new List<Pair>();
        foreach (var block in (await ReadPairs()).Chunk(BlockSize))
        {
            var judgements = engine.Duplicate([.. block.Select(p => new DuplicateRequest(places[p.Place].Description, places[p.Other].Description))]);
            pairs.AddRange(block.Zip(judgements, (p, j) => new Pair(places[p.Place], places[p.Other], j)).Where(p => p.Judgement.Outcome != MatchOutcome.New));
        }

        foreach (var pair in pairs.Where(p => p.Judgement.Outcome == MatchOutcome.Same))
        {
            var (better, lesser) = Rank(places[Root(pair.Place.Id)], places[Root(pair.Other.Id)]);
            // Two places that people described are not merged behind their backs, nor is one somebody is asked about.
            if (better.Id != lesser.Id && !lesser.Curated && lesser.Question != "match" && !IsSettled(better, lesser))
            {
                await change.Merge(lesser.Id, better.Id);
                _merged.Add(lesser.Id, better.Id);
                if (lesser.Record is { } record)
                {
                    await change.Connection.Execute(
                        "update catalog.record set link_evidence = $2::jsonb where id = $1", change.CancellationToken, record,
                        JsonSerializer.Serialize(new[] { pair.Judgement.Evidence with { Id = better.Id.ToString() } }, CatalogEngine.Json));
                }

                foreach (var other in _settled.GetValueOrDefault(lesser.Id) ?? [])
                {
                    Settle(better.Id, other);
                }
            }
        }

        await Ask(pairs.Where(p => !_merged.ContainsKey(p.Place.Id) && !_merged.ContainsKey(p.Other.Id) && !IsSettled(p.Place, p.Other)));
        return _merged.Count;
    }

    private async Task FindPairs(long batch)
    {
        // The strips are wider than the distance. Without them each branch of a chain would be compared with all the others.
        await change.Connection.ExecuteLong("""
            create temporary table here on commit drop as
            select p.id, p.position, p.search_keys[1] as key, floor(st_y(p.position::geometry) / 0.0005)::int as strip
            from catalog.batch b join catalog.place p on st_intersects(p.position::geometry, b.area)
            where b.id = $1 and p.merged_into is null and not p.withdrawn
            """, change.CancellationToken, batch);
        // After the first import of a region nobody has counted its places. Taken for a few, each would be compared with all.
        await change.Connection.ExecuteLong("analyze here", change.CancellationToken);
        await change.Connection.ExecuteLong("""
            create temporary table twin on commit drop as
            select a.id as place, b.id as other
            from here a cross join lateral (values (a.strip - 1), (a.strip), (a.strip + 1)) s (strip)
              join here b on b.key = a.key and b.strip = s.strip and a.id < b.id and st_dwithin(a.position, b.position, $1)
            """, change.CancellationToken, DuplicateRequest.MaxMetres * Tolerance);
    }

    private Task<List<(Guid Place, Guid Other)>> ReadPairs() =>
        change.Connection.QueryLong(
            "select place, other from twin order by place, other", row => (row.GetGuid(0), row.GetGuid(1)), change.CancellationToken);

    private async Task<Dictionary<Guid, Place>> ReadPlaces() =>
        (await change.Connection.QueryLong($"""
            select p.id, {PlaceDescriptions.OfFacts}, p.curated, p.prominence, r.id, v.kind
            from (select place as id from twin union select other from twin) t join catalog.place p on p.id = t.id
              left join catalog.record r on r.place_id = p.id and r.link_kind = 'created' and r.superseded_revision is null
              left join catalog.review v on v.record_id = r.id and v.decision is null
            """, row => new Place(
                row.GetGuid(0), PlaceDescriptions.Read(row, 1, reference),
                row.GetBoolean(PlaceDescriptions.Columns + 1), row.GetFloat(PlaceDescriptions.Columns + 2),
                row.IsDBNull(PlaceDescriptions.Columns + 3) ? null : row.GetInt64(PlaceDescriptions.Columns + 3),
                row.Optional<string>(PlaceDescriptions.Columns + 4)), change.CancellationToken))
        .DistinctBy(p => p.Id).ToDictionary(p => p.Id);

    private async Task ReadSettled()
    {
        foreach (var (place, other) in await change.Connection.QueryLong("""
            with here as (select place as id from twin union select other from twin),
            said as (
              select r.place_id as place, (c ->> 'id')::uuid as other
              from catalog.review v join catalog.record r on r.id = v.record_id, jsonb_array_elements(v.evidence -> 'candidates') c
              where v.decision is null and v.kind = 'match'
              union all
              -- After a doubt about its claims the record is a new one.
              select r.place_id, (c ->> 'id')::uuid
              from catalog.review v join catalog.record o on o.id = v.record_id
                join catalog.record r on r.source_key = o.source_key and r.external_id = o.external_id and r.link_revision = v.decided_revision,
                jsonb_array_elements(v.evidence -> 'candidates') c
              where v.decision = 'create'
              union all
              -- Merged once, and somebody took it back.
              select merged, target from catalog.place_merge where until_revision is not null)
            select distinct coalesce(p.merged_into, p.id), coalesce(o.merged_into, o.id)
            from said s join catalog.place p on p.id = s.place join catalog.place o on o.id = s.other
            where coalesce(p.merged_into, p.id) in (select id from here) and coalesce(o.merged_into, o.id) in (select id from here)
            """, row => (row.GetGuid(0), row.GetGuid(1)), change.CancellationToken))
        {
            Settle(place, other);
        }
    }

    private async Task Ask(IEnumerable<Pair> pairs)
    {
        var questions = pairs.Select(pair =>
        {
            var (better, lesser) = Rank(pair.Place, pair.Other);
            // What somebody entered has no record to ask about, and there is one question at a time about a record.
            var (asked, candidate) = lesser.CanAsk ? (lesser, better) : (better, lesser);
            return (Asked: asked, Evidence: pair.Judgement.Evidence with { Id = candidate.Id.ToString() });
        }).Where(q => q.Asked.CanAsk).GroupBy(q => q.Asked.Record!.Value, q => q.Evidence).ToList();
        await change.Connection.ExecuteLong("""
            insert into catalog.review as v (record_id, kind, evidence, opened_revision)
            select q.record, 'match', jsonb_build_object('candidates', q.candidates), $3 from unnest($1, $2) q (record, candidates)
            on conflict (record_id) where decision is null do update set
              evidence = jsonb_set(v.evidence, '{candidates}', (excluded.evidence -> 'candidates') || (v.evidence -> 'candidates'))
            """, change.CancellationToken, questions.Select(q => q.Key).ToArray(),
            new Npgsql.NpgsqlParameter
            {
                Value = questions.Select(q => JsonSerializer.Serialize(q.OrderBy(e => e.Verdict).ThenBy(e => e.Metres), CatalogEngine.Json)).ToArray(),
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Jsonb,
            }, change.Revision);
    }

    /// <summary>The place that stays is the one people described, then the better known one, then the older one.</summary>
    private static (Place Better, Place Lesser) Rank(Place a, Place b) =>
        (b.Curated, b.Prominence, a.Id).CompareTo((a.Curated, a.Prominence, b.Id)) > 0 ? (b, a) : (a, b);

    private Guid Root(Guid place) => _merged.TryGetValue(place, out var target) ? Root(target) : place;

    private bool IsSettled(Place a, Place b) => _settled.GetValueOrDefault(a.Id)?.Contains(b.Id) == true;

    private void Settle(Guid a, Guid b)
    {
        (_settled.TryGetValue(a, out var ofA) ? ofA : _settled[a] = []).Add(b);
        (_settled.TryGetValue(b, out var ofB) ? ofB : _settled[b] = []).Add(a);
    }

    /// <param name="Record">The one the place was created for, unless the source has replaced it.</param>
    /// <param name="Question">The kind of the open question about this record.</param>
    private sealed record Place(Guid Id, PlaceDescription Description, bool Curated, float Prominence, long? Record, string? Question)
    {
        public bool CanAsk => Record is not null && Question != "continuity";
    }

    private sealed record Pair(Place Place, Place Other, Judgement Judgement);
}
