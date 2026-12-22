using System.Diagnostics;
using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using NpgsqlTypes;

namespace Gkp.Platform.Importing;

/// <summary>
/// The change of the catalog that publishes one batch of a supplement: a source whose identifiers other sources name for
/// their places. Its records are linked by these identifiers alone, and anew each time: whoever named a wrong one may have
/// corrected it.
/// </summary>
internal sealed class SupplementPublication(CatalogChange change, CatalogEngine engine, Reference reference, long batch, string source, string region)
{
    private const int BlockSize = 5_000;

    /// <summary>What another source calls its claim with an identifier of this one.</summary>
    private readonly string _claim = $"source_{source}";

    public async Task<BatchResult> Run()
    {
        var watch = Stopwatch.StartNew();
        await Execute("""
            create temporary table named on commit drop as
            select distinct claims ->> $1 as external_id, place_id from catalog.record
            where claims ? $1 and superseded_revision is null and place_id is not null
            """, _claim);
        await Execute("analyze named");
        await Identify();

        var missing = await Count("""
            with gone as (
              update catalog.record r set missing_since = $1
              where r.source_key = $2 and r.region = $3 and r.missing_since is null
                and not exists (select from catalog.batch_record b where b.batch_id = $1 and b.external_id = r.external_id)
              returning 1)
            select count(*)::int from gone
            """, batch, source, region);
        await Execute("""
            create temporary table next on commit drop as
            select b.external_id, r.place_id as before, l.place_id as after, r.claims is distinct from b.claims as changed
            from catalog.batch_record b
              left join link l on l.external_id = b.external_id
              left join catalog.record r on r.source_key = $2 and r.external_id = b.external_id and r.superseded_revision is null
            where b.batch_id = $1
            """, batch, source);
        await Publish();
        var orphans = await change.Connection.QueryLong("""
            with orphan as (
              select r.id, r.place_id from catalog.record r
              where r.source_key = $1 and r.missing_since is not null and r.place_id is not null
                and not exists (select from named n where n.external_id = r.external_id and n.place_id = r.place_id))
            update catalog.record r set place_id = null, link_kind = null, link_revision = null, link_rules = null, link_evidence = null
            from orphan o where r.id = o.id returning o.place_id
            """, row => row.GetGuid(0), change.CancellationToken, source);
        change.Affect(orphans);
        change.Affect(await change.Connection.QueryLong("""
            select place from next cross join lateral (values (before), (after)) p (place)
            where place is not null and (changed or before is distinct from after)
            """, row => row.GetGuid(0), change.CancellationToken));

        var (matched, changed, unlinked, records) = (await change.Connection.QueryLong("""
            select (count(*) filter (where before is null and after is not null))::int,
              (count(*) filter (where before is not null and after is not null and (changed or before <> after)))::int,
              (count(*) filter (where after is null))::int, count(*)::int
            from next
            """, row => (row.GetInt32(0), row.GetInt32(1), row.GetInt32(2), row.GetInt32(3)), change.CancellationToken))[0];
        var placesChanged = await change.Resolve();
        return new(0, matched, 0, changed, records - matched - changed - unlinked, 0, missing, placesChanged,
            Math.Round(watch.Elapsed.TotalSeconds, 1), unlinked);
    }

    /// <summary>Writes to the temporary table <c>link</c> which place each record describes.</summary>
    private async Task Identify()
    {
        await Execute("create temporary table link (external_id text primary key, place_id uuid not null, evidence jsonb not null) on commit drop");

        // The record goes to the place that names it and not to the one that was merged into, so that both part again.
        var rows = await change.Connection.QueryLong($"""
            select distinct on (b.external_id, p.id) n.place_id, b.external_id,
              {PlaceDescriptions.OfClaims("b")}, {PlaceDescriptions.OfFacts}
            from named n
              join catalog.batch_record b on b.batch_id = $1 and b.external_id = n.external_id
              join catalog.place m on m.id = n.place_id
              join catalog.place p on p.id = coalesce(m.merged_into, m.id)
            order by b.external_id, p.id, m.merged_into nulls first, m.id
            """, row => (
                Record: row.GetString(1), Description: PlaceDescriptions.Read(row, 2, reference),
                Place: PlaceDescriptions.Read(row, 2 + PlaceDescriptions.Columns, reference, row.GetGuid(0).ToString())),
            change.CancellationToken, batch);
        foreach (var block in rows.GroupBy(r => r.Record).Chunk(BlockSize))
        {
            var decisions = engine.Identify([.. block.Select(r => new MatchRequest(r.First().Description, [.. r.Select(c => c.Place)]))]);
            await using var writer = await change.Connection.BeginBinaryImportAsync(
                "copy link (external_id, place_id, evidence) from stdin (format binary)", change.CancellationToken);
            foreach (var (record, decision) in block.Zip(decisions).Where(d => d.Second.Id is not null))
            {
                await writer.StartRowAsync(change.CancellationToken);
                await writer.WriteAsync(record.Key, NpgsqlDbType.Text, change.CancellationToken);
                await writer.WriteAsync(Guid.Parse(decision.Id!), NpgsqlDbType.Uuid, change.CancellationToken);
                await writer.WriteAsync(JsonSerializer.Serialize(decision.Evidence, CatalogEngine.Json), NpgsqlDbType.Jsonb, change.CancellationToken);
            }

            await writer.CompleteAsync(change.CancellationToken);
        }
    }

    private Task<int> Publish() => Execute("""
        insert into catalog.record as r (source_key, external_id, region, place_id, claims, confidence, content_hash, batch_id,
          link_kind, link_revision, link_rules, link_evidence)
        select $2, b.external_id, $3, l.place_id, b.claims, b.confidence, b.content_hash, b.batch_id,
          case when l.place_id is not null then 'matched' end, case when l.place_id is not null then $4::bigint end,
          case when l.place_id is not null then $5 end, l.evidence
        from catalog.batch_record b left join link l on l.external_id = b.external_id
        where b.batch_id = $1
        on conflict (source_key, external_id) where superseded_revision is null do update set
          region = excluded.region, place_id = excluded.place_id, claims = excluded.claims, confidence = excluded.confidence,
          content_hash = excluded.content_hash, batch_id = excluded.batch_id, missing_since = null, link_kind = excluded.link_kind,
          link_revision = case when r.place_id = excluded.place_id then r.link_revision else excluded.link_revision end,
          link_rules = excluded.link_rules, link_evidence = excluded.link_evidence
        """, batch, source, region, change.Revision, engine.RulesVersion);

    private Task<int> Execute(string sql, params object?[] values) => change.Connection.ExecuteLong(sql, change.CancellationToken, values);

    private async Task<int> Count(string sql, params object?[] values) =>
        (await change.Connection.QueryLong(sql, row => row.GetInt32(0), change.CancellationToken, values))[0];
}
