using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;

namespace Gkp.Platform.Reviews;

/// <summary>Carries out what a person decided about a record. Each decision is one change of the catalog.</summary>
public sealed class ReviewDecisions(CatalogWriter writer, CatalogEngine engine)
{
    private const int MaxNote = 1_000;

    public Task Decide(string actor, long id, DecideReview request, CancellationToken cancellationToken)
    {
        if (request.Decision == ReviewDecision.Link != request.PlaceId is not null)
        {
            throw ProblemException.Invalid("'placeId' belongs to the decision 'link' and to no other.");
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : Attributes.Text("note", request.Note, MaxNote, multiline: true);
        return writer.Write(new(actor, "review", note), async change =>
        {
            var review = (await change.Connection.Query("""
                select v.record_id, r.source_key, coalesce(p.merged_into, p.id), p.merged_into is not null, coalesce(t.withdrawn, p.withdrawn),
                  v.kind = 'continuity', v.evidence
                from catalog.review v join catalog.record r on r.id = v.record_id
                  left join catalog.place p on p.id = r.place_id left join catalog.place t on t.id = p.merged_into
                where v.id = $1 and v.decision is null
                """, row => new Review(
                    row.GetInt64(0), row.GetString(1), row.GetGuid(2), row.GetBoolean(3), row.GetBoolean(4), row.GetBoolean(5),
                    row.GetFieldValue<JsonElement>(6).Deserialize<ReviewEvidence>(CatalogEngine.Json)!), cancellationToken, id)).SingleOrDefault()
                ?? throw ProblemException.NotFound($"There is no open review {id}.");
            change.About(review.Place);

            var target = request.PlaceId is { } asked ? await Target(change, review, asked) : (Guid?)null;
            if (!review.IsContinuity)
            {
                await Settle(change, actor, review, request.Decision, target);
            }
            else if (request.Decision == ReviewDecision.Keep)
            {
                await Keep(change, id, review);
            }
            else
            {
                // What the source said until now stays with the place it described.
                var record = await Succeed(change, id, review);
                var isNew = request.Decision == ReviewDecision.Create;
                await Assign(change, actor, record, review, isNew ? Guid.CreateVersion7(change.Now) : target, isNew);
            }

            return await change.Connection.Execute(
                "update catalog.review set decision = $2, decided_by = $3, decided_revision = $4 where id = $1", cancellationToken,
                id, request.Decision.ToString().ToLowerInvariant(), actor, change.Revision);
        }, cancellationToken);
    }

    /// <summary>Whether the place that the import created for a record is one the catalog had already.</summary>
    private async Task Settle(CatalogChange change, string actor, Review review, ReviewDecision decision, Guid? target)
    {
        switch (decision)
        {
            case ReviewDecision.Keep:
                throw ProblemException.Conflict("'keep' belongs to a record that changed. Decide 'create' when this one has a place of its own.");
            // Somebody answered the question at the place already.
            case ReviewDecision.Link when target == review.Place:
            case ReviewDecision.Create:
                break;
            case var _ when review.Merged:
                throw ProblemException.Conflict($"The place of the record was merged into {review.Place}. Link to that one, or undo the merge.");
            case ReviewDecision.Link when review.Withdrawn:
                throw ProblemException.Conflict("The place of the record is withdrawn. Reinstate it first.");
            case ReviewDecision.Link:
                await Supersede(change, review.Source, target!.Value);
                await change.Merge(review.Place, target.Value);
                break;
            case ReviewDecision.Dismiss:
                await change.SetWithdrawn(review.Place, true);
                break;
        }

        await change.Connection.Execute("""
            update catalog.record set link_kind = $2, link_by = $3, link_revision = $4, link_rules = $5, link_evidence = $6::jsonb where id = $1
            """, change.CancellationToken, review.Record,
            target is null ? "created" : "manual", actor, change.Revision, engine.RulesVersion, Evidence(review, target));
    }

    /// <summary>The new claims count for the place the record described all along.</summary>
    private static async Task Keep(CatalogChange change, long id, Review review)
    {
        await change.Connection.Execute("""
            update catalog.record r set claims = v.proposed, confidence = v.proposed_confidence, content_hash = v.proposed_hash, batch_id = v.proposed_batch_id
            from catalog.review v where v.id = $1 and r.id = v.record_id
            """, change.CancellationToken, id);
        change.Affect(review.Place);
    }

    /// <summary>Gives the identifier of the source a new record with the new claims, which belongs to no place yet.</summary>
    private static async Task<long> Succeed(CatalogChange change, long id, Review review)
    {
        await change.Connection.Execute("""
            update catalog.record r set superseded_revision = $2, missing_since = v.proposed_batch_id
            from catalog.review v where v.id = $1 and r.id = v.record_id
            """, change.CancellationToken, id, change.Revision);
        change.Affect(review.Place);
        return await change.Connection.Scalar<long>("""
            insert into catalog.record (source_key, external_id, region, dismissed, claims, confidence, content_hash, batch_id)
            select r.source_key, r.external_id, r.region, true, v.proposed, v.proposed_confidence, v.proposed_hash, v.proposed_batch_id
            from catalog.review v join catalog.record r on r.id = v.record_id where v.id = $1
            returning id
            """, change.CancellationToken, id);
    }

    /// <param name="place">Null when the record describes no place of the catalog.</param>
    private async Task Assign(CatalogChange change, string actor, long record, Review review, Guid? place, bool isNew)
    {
        if (place is { } linked)
        {
            await Supersede(change, review.Source, linked);
            change.Affect(linked);
        }

        await change.Connection.Execute("""
            update catalog.record set place_id = $2, dismissed = $2 is null, link_kind = $3, link_by = $4, link_revision = $5,
              link_rules = $6, link_evidence = $7::jsonb
            where id = $1
            """, change.CancellationToken, record,
            new Npgsql.NpgsqlParameter { Value = place ?? (object)DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Uuid },
            place is null ? null : isNew ? "created" : "manual", actor, change.Revision, engine.RulesVersion, Evidence(review, place));
    }

    /// <summary>The source has another identifier for the place now, so what it said under the old one counts no longer.</summary>
    private static Task<int> Supersede(CatalogChange change, string source, Guid place) =>
        change.Connection.Execute("""
            update catalog.record set superseded_revision = $3
            where source_key = $2 and missing_since is not null and superseded_revision is null
              and place_id in (select id from catalog.place where id = $1 or merged_into = $1)
            """, change.CancellationToken, place, source, change.Revision);

    private static string? Evidence(Review review, Guid? place) =>
        review.Evidence.Candidates.Where(c => c.Id == place?.ToString()).ToArray() is { Length: > 0 } evidence
            ? JsonSerializer.Serialize(evidence, CatalogEngine.Json) : null;

    private static async Task<Guid> Target(CatalogChange change, Review review, Guid id)
    {
        var place = (await change.Connection.Query(
            "select merged_into from catalog.place where id = $1", row => (MergedInto: row.IsDBNull(0) ? (Guid?)null : row.GetGuid(0), Exists: true),
            change.CancellationToken, id)).SingleOrDefault();
        return place switch
        {
            { Exists: false } => throw ProblemException.Conflict($"There is no place {id} to link to."),
            { MergedInto: { } target } => throw ProblemException.Conflict($"The place was merged into {target}. Link to that one."),
            _ when review.IsContinuity && review.Place == id => throw ProblemException.Conflict("The record describes that place already. Decide 'keep' to take the new claims."),
            _ => id,
        };
    }

    /// <param name="Place">The one the record describes so far. When it was merged, the one it redirects to.</param>
    private sealed record Review(
        long Record, string Source, Guid Place, bool Merged, bool Withdrawn, bool IsContinuity, ReviewEvidence Evidence);
}
