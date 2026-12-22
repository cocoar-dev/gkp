using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;

namespace Gkp.Platform.Reviews;

/// <summary>What the engine found when the review was opened, as <c>catalog.review</c> keeps it.</summary>
/// <param name="Candidates">Places the record may describe, the best first.</param>
/// <param name="Continuity">For <c>continuity</c>: how the new claims compare with the old ones.</param>
internal sealed record ReviewEvidence(IReadOnlyList<MatchEvidence> Candidates, MatchEvidence? Continuity);

/// <summary>The questions that wait for a person, those about the best known places first.</summary>
public sealed class ReviewReader(CatalogReader catalog, PlaceReader places)
{
    private const int DefaultLimit = 50;
    private const int MaxLimit = 200;

    public Task<ReviewList> Open(string? kind, int? limit, CancellationToken cancellationToken)
    {
        if (kind is not (null or "match" or "continuity"))
        {
            throw ProblemException.Invalid("'kind' must be match or continuity.");
        }

        if (limit is <= 0 or > MaxLimit)
        {
            throw ProblemException.Invalid($"'limit' must be from 1 to {MaxLimit}.");
        }

        return catalog.Read(async snapshot =>
        {
            const string Condition = "v.decision is null and ($1::text is null or v.kind = $1)";
            var open = await snapshot.Connection.Scalar<int>($"select count(*)::int from catalog.review v where {Condition}", snapshot.CancellationToken, kind);
            var rows = await snapshot.Connection.Query($"""
                select {PlaceInspection.RecordColumns}, v.id, v.kind, v.evidence, v.proposed
                from {PlaceInspection.RecordTables} join catalog.review v on v.record_id = r.id join catalog.place p on p.id = r.place_id
                where {Condition}
                order by p.prominence desc, v.id limit $2
                """, row => (
                    Record: PlaceInspection.Record(row), Id: row.GetInt64(13), Kind: row.GetString(14),
                    Evidence: row.GetFieldValue<JsonElement>(15).Deserialize<ReviewEvidence>(CatalogEngine.Json)!,
                    Proposed: row.IsDBNull(16) ? null : PlaceInspection.Claims(row.GetFieldValue<JsonElement>(16))),
                snapshot.CancellationToken, kind, limit ?? DefaultLimit);

            // A place may have been merged since the review was opened. Then the decision is about the other one.
            var asked = rows.SelectMany(r => r.Evidence.Candidates.Select(c => Guid.Parse(c.Id)).Append(r.Record.PlaceId!.Value));
            var current = (await snapshot.Connection.Query(
                "select p.id, t.id, t.withdrawn from catalog.place p join catalog.place t on t.id = coalesce(p.merged_into, p.id) where p.id = any($1)",
                row => (Id: row.GetGuid(0), Target: row.GetGuid(1), Withdrawn: row.GetBoolean(2)), snapshot.CancellationToken, asked.Distinct().ToArray()))
                .ToDictionary(p => p.Id);
            var summaries = await places.Summaries(snapshot, current.Values.Select(c => c.Target).Distinct());

            return new ReviewList(open, [.. rows.Select(row => new ReviewInfo(
                row.Id, row.Kind, row.Record, row.Proposed,
                summaries[current[row.Record.PlaceId!.Value].Target],
                [.. row.Evidence.Candidates.Select(c => (Evidence: c, Place: current[Guid.Parse(c.Id)])).DistinctBy(c => c.Place.Target)
                    .Select(c => new SimilarPlace(summaries[c.Place.Target], new(
                        c.Evidence.Verdict == MatchOutcome.Same ? "same" : "uncertain", c.Evidence.Metres, c.Evidence.Name,
                        c.Place.Withdrawn ? [.. c.Evidence.Reasons, "withdrawn"] : c.Evidence.Reasons)))]))]);
        }, cancellationToken);
    }
}
