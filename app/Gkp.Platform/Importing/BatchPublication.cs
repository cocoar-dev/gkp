using System.Diagnostics;
using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using NpgsqlTypes;

namespace Gkp.Platform.Importing;

/// <summary>
/// The change of the catalog that publishes one batch. Works on sets: the statements see all records of the batch at once,
/// and only what the engine has to judge passes through this process, in blocks.
/// </summary>
internal sealed class BatchPublication(
    CatalogChange change, CatalogEngine engine, Reference reference, RecordMatching matching, long batch, string source, string region, string release)
{
    private const int BlockSize = 5_000;

    /// <summary>What a record keeps when it is delivered again, for a table <c>b</c> with the delivered one.</summary>
    private const string Delivered = """
        claims = b.claims, confidence = b.confidence, content_hash = b.content_hash, batch_id = b.batch_id, missing_since = null
        """;

    public async Task<BatchResult> Run()
    {
        var watch = Stopwatch.StartNew();
        await Execute(RecordMatching.Tables);
        await Compare();
        var missing = await MarkMissing();
        await Repeat();
        var changed = await Continue();
        await Arrive();
        await matching.Match(change, source, batch);
        var (created, matched) = await Link();
        await OpenReviews();
        // Compares places, and new ones exist from here on.
        var placesChanged = await change.Resolve();
        var merged = await new DuplicatePlaces(change, engine, reference).Merge(batch);

        var (open, doubted) = (await change.Connection.QueryLong("""
            select count(*)::int, (count(*) filter (where v.kind = 'continuity'))::int
            from catalog.review v join catalog.record r on r.id = v.record_id
              join catalog.batch_record b on b.batch_id = $1 and b.external_id = r.external_id
            where v.decision is null and r.source_key = $2 and r.superseded_revision is null
            """, row => (row.GetInt32(0), row.GetInt32(1)), change.CancellationToken, batch, source))[0];
        var records = await Count("select record_count from catalog.batch where id = $1", batch);
        return new(created, matched, merged, changed, records - created - matched - changed - doubted, open, missing, placesChanged,
            Math.Round(watch.Elapsed.TotalSeconds, 1));
    }

    /// <summary>
    /// Puts the delivered records that the catalog knows beside what it knows, and ends the doubts about claims that are no
    /// longer delivered.
    /// </summary>
    private async Task Compare()
    {
        await Execute("""
            create temporary table known (
              id bigint primary key, external_id text not null, place_id uuid, dismissed boolean not null,
              -- Everything is as before; or at least what the source says, and only its confidence is another one.
              same boolean not null, same_claims boolean not null,
              -- A person is asked already whether these claims are still about the same place.
              waiting boolean not null) on commit drop
            """);

        // Regions may overlap. What a newer release said there is not undone by this one.
        var newer = (await change.Connection.QueryLong(
            "select id, release from catalog.batch where source_key = $1 and region <> $2 and status = 'published'",
            row => (Id: row.GetInt64(0), Release: row.GetString(1)), change.CancellationToken, source, region))
            .Where(b => ReleaseOrder.Compare(b.Release, release) > 0).Select(b => b.Id).ToArray();
        await Execute("""
            insert into known
            select r.id, r.external_id, r.place_id, r.dismissed,
              r.content_hash = b.content_hash, r.content_hash = b.content_hash or r.claims = b.claims,
              coalesce(v.proposed = b.claims, false)
            from catalog.batch_record b
            join catalog.record r on r.source_key = $2 and r.external_id = b.external_id and r.superseded_revision is null
            left join catalog.review v on v.record_id = r.id and v.decision is null and v.kind = 'continuity'
            where b.batch_id = $1 and (r.region = $3 or r.batch_id <> all($4))
            """, batch, source, region, newer);
        await Execute("analyze known");
        await Execute("""
            update catalog.review v set decision = 'obsolete', decided_revision = $1
            from known k where v.record_id = k.id and v.decision is null and v.kind = 'continuity' and not k.waiting
            """, change.Revision);
        // The same question about another confidence.
        await Execute("""
            update catalog.review v set proposed_confidence = b.confidence, proposed_hash = b.content_hash, proposed_batch_id = b.batch_id
            from known k join catalog.batch_record b on b.batch_id = $1 and b.external_id = k.external_id
            where v.record_id = k.id and v.decision is null and v.kind = 'continuity'
            """, batch);
    }

    /// <summary>
    /// A record that is gone says nothing about its place, so only the record gets a mark. Whether that place is another one
    /// of the catalog remains a question.
    /// </summary>
    private async Task<int> MarkMissing()
    {
        var missing = await Execute("""
            update catalog.record r set missing_since = $1
            where r.source_key = $2 and r.region = $3 and r.missing_since is null
              and not exists (select from catalog.batch_record b where b.batch_id = $1 and b.external_id = r.external_id)
            """, batch, source, region);
        await Execute("""
            update catalog.review v set decision = 'obsolete', decided_revision = $2
            from catalog.record r where v.record_id = r.id and v.decision is null and v.kind = 'continuity' and r.missing_since = $1
            """, batch, change.Revision);
        return missing;
    }

    /// <summary>Records that say the same as before. Nothing about their places changes, except how sure the source is.</summary>
    private async Task Repeat()
    {
        await Execute($"""
            update catalog.record r set region = $2, {Delivered}
            from known k join catalog.batch_record b on b.batch_id = $1 and b.external_id = k.external_id
            where r.id = k.id and k.same_claims
              and (not k.same or r.region <> $2 or r.missing_since is not null
                or $3 <> (select o.release from catalog.batch o where o.id = r.batch_id))
            """, batch, region, release);
        // Still delivered, but what it says now waits for a person.
        await Execute("""
            update catalog.record r set region = $1, missing_since = null
            from known k where r.id = k.id and k.waiting and not k.same_claims and (r.region <> $1 or r.missing_since is not null)
            """, region);
        change.Affect(await change.Connection.QueryLong(
            "select distinct place_id from known where same_claims and not same and place_id is not null",
            row => row.GetGuid(0), change.CancellationToken));
    }

    /// <summary>Records that say something new. The new claims count when they still describe the same place.</summary>
    private async Task<int> Continue()
    {
        await Execute("create temporary table judged (id bigint primary key, same boolean not null, evidence jsonb not null) on commit drop");
        for (var last = 0L; ;)
        {
            var block = await change.Connection.QueryLong($"""
                select k.id, {PlaceDescriptions.OfClaims("r")}, {PlaceDescriptions.OfClaims("b")}
                from (
                  select id, external_id from known
                  where id > $1 and not same_claims and not waiting
                  order by id limit $2) k
                join catalog.record r on r.id = k.id
                join catalog.batch_record b on b.batch_id = $3 and b.external_id = k.external_id
                """, row => (
                    Id: row.GetInt64(0), Request: new ContinuityRequest(
                        PlaceDescriptions.Read(row, 1, reference), PlaceDescriptions.Read(row, 1 + PlaceDescriptions.Columns, reference))),
                change.CancellationToken, last, BlockSize, batch);
            if (block.Count == 0)
            {
                break;
            }

            last = block.Max(r => r.Id);
            var decisions = engine.Continuity([.. block.Select(r => r.Request)]);
            await using var writer = await change.Connection.BeginBinaryImportAsync(
                "copy judged (id, same, evidence) from stdin (format binary)", change.CancellationToken);
            foreach (var (id, decision) in block.Zip(decisions, (r, d) => (r.Id, d)))
            {
                await writer.StartRowAsync(change.CancellationToken);
                await writer.WriteAsync(id, NpgsqlDbType.Bigint, change.CancellationToken);
                await writer.WriteAsync(decision.Outcome == MatchOutcome.Same, NpgsqlDbType.Boolean, change.CancellationToken);
                await writer.WriteAsync(JsonSerializer.Serialize(decision.Evidence, CatalogEngine.Json), NpgsqlDbType.Jsonb, change.CancellationToken);
            }

            await writer.CompleteAsync(change.CancellationToken);
        }

        await Execute("analyze judged");
        var places = await change.Connection.QueryLong($"""
            update catalog.record r set region = $2, {Delivered}
            from judged j join known k on k.id = j.id join catalog.batch_record b on b.batch_id = $1 and b.external_id = k.external_id
            where r.id = j.id and j.same
            returning r.place_id
            """, row => row.IsDBNull(0) ? (Guid?)null : row.GetGuid(0), change.CancellationToken, batch, region);
        change.Affect(places.OfType<Guid>());
        return places.Count;
    }

    /// <summary>
    /// Collects the records whose place is not known: new ones, and those that describe something else than before.
    /// </summary>
    private async Task Arrive()
    {
        await Execute($"""
            insert into arrival
            select b.external_id, {RecordMatching.ArrivalColumns("b")}, false
            from catalog.batch_record b
            where b.batch_id = $1 and not exists (
              select from catalog.record r where r.source_key = $2 and r.external_id = b.external_id and r.superseded_revision is null)
            """, batch, source);
        await Execute($"""
            insert into arrival
            select b.external_id, {RecordMatching.ArrivalColumns("b")}, k.place_id is not null
            from judged j join known k on k.id = j.id join catalog.batch_record b on b.batch_id = $1 and b.external_id = k.external_id
            where not j.same
            """, batch);
    }

    private async Task<(int Created, int Matched)> Link()
    {
        // The source has another identifier for the place now, so what it said under the old one counts no longer.
        await Execute("""
            with members as (
              select place_id from verdict where kind = 'matched'
              union all
              select p.id from verdict v join catalog.place p on p.merged_into = v.place_id where v.kind = 'matched')
            update catalog.record r set superseded_revision = $1
            from members m
            where r.place_id = m.place_id and r.source_key = $2 and r.missing_since is not null and r.superseded_revision is null
            """, change.Revision, source);
        await Execute("""
            insert into catalog.record as r (source_key, external_id, region, place_id, claims, confidence, content_hash, batch_id,
              link_kind, link_revision, link_rules, link_evidence)
            select $2, b.external_id, $3, v.place_id, b.claims, b.confidence, b.content_hash, b.batch_id,
              case v.kind when 'matched' then 'matched' else 'created' end, $4, $5, case v.kind when 'matched' then v.evidence end
            from verdict v join catalog.batch_record b on b.batch_id = $1 and b.external_id = v.external_id
            where v.kind <> 'in_doubt'
            on conflict (source_key, external_id) where superseded_revision is null do update set
              region = excluded.region, place_id = excluded.place_id, claims = excluded.claims, confidence = excluded.confidence,
              content_hash = excluded.content_hash, batch_id = excluded.batch_id, missing_since = null, dismissed = false,
              link_kind = excluded.link_kind, link_by = null, link_revision = excluded.link_revision, link_rules = excluded.link_rules,
              link_evidence = excluded.link_evidence
            """, batch, source, region, change.Revision, engine.RulesVersion);
        var matched = await change.Connection.QueryLong(
            "select place_id from verdict where kind = 'matched'", row => row.GetGuid(0), change.CancellationToken);
        change.Affect(matched);
        return (await Count("select count(*)::int from verdict where kind in ('created', 'review')"), matched.Count);
    }

    private async Task OpenReviews()
    {
        await Execute("""
            insert into catalog.review (record_id, kind, evidence, opened_revision)
            select r.id, 'match', jsonb_build_object('candidates', v.evidence), $2
            from verdict v join catalog.record r on r.source_key = $1 and r.external_id = v.external_id and r.superseded_revision is null
            where v.kind = 'review'
            """, source, change.Revision);
        // First of all whether the record still describes its place.
        await Execute("""
            update catalog.review v set decision = 'obsolete', decided_revision = $1
            from verdict d join known k on k.external_id = d.external_id
            where d.kind = 'in_doubt' and v.record_id = k.id and v.decision is null
            """, change.Revision);
        await Execute("""
            insert into catalog.review (record_id, kind, evidence, proposed, proposed_confidence, proposed_hash, proposed_batch_id, opened_revision)
            select k.id, 'continuity', jsonb_build_object('candidates', v.evidence, 'continuity', j.evidence),
              b.claims, b.confidence, b.content_hash, b.batch_id, $2
            from verdict v join known k on k.external_id = v.external_id join judged j on j.id = k.id
              join catalog.batch_record b on b.batch_id = $1 and b.external_id = v.external_id
            where v.kind = 'in_doubt'
            """, batch, change.Revision);
        await Execute("""
            update catalog.record r set region = $1, missing_since = null
            from verdict v join known k on k.external_id = v.external_id
            where v.kind = 'in_doubt' and r.id = k.id and (r.region <> $1 or r.missing_since is not null)
            """, region);
    }

    private Task<int> Execute(string sql, params object?[] values) => change.Connection.ExecuteLong(sql, change.CancellationToken, values);

    private async Task<int> Count(string sql, params object?[] values) =>
        (await change.Connection.QueryLong(sql, row => row.GetInt32(0), change.CancellationToken, values))[0];
}
