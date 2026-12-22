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
                select v.record_id, r.source_key, r.place_id, v.kind = 'continuity', v.evidence
                from catalog.review v join catalog.record r on r.id = v.record_id where v.id = $1 and v.decision is null
                """, row => new Review(
                    row.GetInt64(0), row.GetString(1), row.IsDBNull(2) ? null : row.GetGuid(2), row.GetBoolean(3),
                    row.GetFieldValue<JsonElement>(4).Deserialize<ReviewEvidence>(CatalogEngine.Json)!), cancellationToken, id)).SingleOrDefault()
                ?? throw ProblemException.NotFound($"There is no open review {id}.");

            if (request.Decision == ReviewDecision.Keep)
            {
                await Keep(change, id, review);
            }
            else
            {
                var place = request.Decision switch
                {
                    ReviewDecision.Link => await Target(change, review, request.PlaceId!.Value),
                    ReviewDecision.Create => Guid.CreateVersion7(change.Now),
                    _ => (Guid?)null,
                };
                // What the source said until now stays with the place it described.
                var record = review.IsContinuity ? await Succeed(change, id, review) : review.Record;
                await Assign(change, actor, record, review, place, request.Decision == ReviewDecision.Create);
            }

            return await change.Connection.Execute(
                "update catalog.review set decision = $2, decided_by = $3, decided_revision = $4 where id = $1", cancellationToken,
                id, request.Decision.ToString().ToLowerInvariant(), actor, change.Revision);
        }, cancellationToken);
    }

    /// <summary>The new claims count for the place the record described all along.</summary>
    private static async Task Keep(CatalogChange change, long id, Review review)
    {
        if (!review.IsContinuity)
        {
            throw ProblemException.Conflict("The record describes no place yet that it could keep.");
        }

        await change.Connection.Execute("""
            update catalog.record r set claims = v.proposed, confidence = v.proposed_confidence, content_hash = v.proposed_hash, batch_id = v.proposed_batch_id
            from catalog.review v where v.id = $1 and r.id = v.record_id
            """, change.CancellationToken, id);
        change.Affect(review.Place!.Value);
    }

    /// <summary>Gives the identifier of the source a new record with the new claims.</summary>
    private static async Task<long> Succeed(CatalogChange change, long id, Review review)
    {
        await change.Connection.Execute("""
            update catalog.record r set superseded_revision = $2, missing_since = v.proposed_batch_id
            from catalog.review v where v.id = $1 and r.id = v.record_id
            """, change.CancellationToken, id, change.Revision);
        change.Affect(review.Place!.Value);
        return await change.Connection.Scalar<long>("""
            insert into catalog.record (source_key, external_id, region, claims, confidence, content_hash, batch_id)
            select r.source_key, r.external_id, r.region, v.proposed, v.proposed_confidence, v.proposed_hash, v.proposed_batch_id
            from catalog.review v join catalog.record r on r.id = v.record_id where v.id = $1
            returning id
            """, change.CancellationToken, id);
    }

    /// <param name="place">Null when the record describes no place of the catalog.</param>
    private async Task Assign(CatalogChange change, string actor, long record, Review review, Guid? place, bool isNew)
    {
        if (place is { } linked)
        {
            // The source has another identifier for the place now, so what it said under the old one counts no longer.
            await change.Connection.Execute("""
                update catalog.record set superseded_revision = $3
                where source_key = $2 and missing_since is not null and superseded_revision is null
                  and place_id in (select id from catalog.place where id = $1 or merged_into = $1)
                """, change.CancellationToken, linked, review.Source, change.Revision);
            change.Affect(linked);
        }

        var evidence = review.Evidence.Candidates.Where(c => place is not null && c.Id == place.ToString()).ToArray();
        await change.Connection.Execute("""
            update catalog.record set place_id = $2, dismissed = $2 is null, link_kind = $3, link_by = $4, link_revision = $5,
              link_rules = $6, link_evidence = $7::jsonb
            where id = $1
            """, change.CancellationToken, record,
            new Npgsql.NpgsqlParameter { Value = place ?? (object)DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Uuid },
            place is null ? null : isNew ? "created" : "manual", actor, change.Revision, engine.RulesVersion,
            evidence.Length > 0 ? JsonSerializer.Serialize(evidence, CatalogEngine.Json) : null);
    }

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

    private sealed record Review(long Record, string Source, Guid? Place, bool IsContinuity, ReviewEvidence Evidence);
}
