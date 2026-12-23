using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Npgsql;

namespace Gkp.Platform.Reports;

/// <summary>
/// What was reported and what became of it. Nobody checked a report, so only editors and whoever wrote it see it: everywhere here,
/// <c>reporter</c> is the identifier of somebody who sees only their own, and null for an editor.
/// </summary>
public sealed class ReportReader(CatalogReader catalog, PlaceReader places)
{
    private const int DefaultLimit = 50;
    private const int MaxLimit = 200;

    private static readonly string[] Statuses = [.. Enum.GetValues<ReportStatus>().Select(ReportInbox.Name)];

    /// <param name="place">Also finds the reports about places that were merged into this one.</param>
    public Task<ReportList> Find(string? status, Guid? place, int? limit, string? reporter, CancellationToken cancellationToken)
    {
        var statuses = string.IsNullOrWhiteSpace(status) ? Statuses : status.Split(',', StringSplitOptions.TrimEntries);
        if (!statuses.All(Statuses.Contains))
        {
            throw ProblemException.Invalid("'status' must be one or more of open, done and declined, separated by commas.");
        }

        if (limit is <= 0 or > MaxLimit)
        {
            throw ProblemException.Invalid($"'limit' must be from 1 to {MaxLimit}.");
        }

        return catalog.Read(async snapshot => new ReportList(
            await snapshot.Connection.Scalar<int>(
                "select count(*)::int from inbox.report where status = 'open' and ($1::text is null or reporter = $1)", snapshot.CancellationToken, reporter),
            await Read(snapshot, reporter, """
                ($1::text is null or r.reporter = $1) and r.status = any($2)
                  and ($3::uuid is null or r.place_id in (select id from catalog.place where id = $3 or merged_into = $3))
                order by r.id desc limit $4
                """, reporter, statuses, place, limit ?? DefaultLimit)), cancellationToken);
    }

    public Task<ReportInfo> One(long id, string? reporter, CancellationToken cancellationToken) =>
        catalog.Read(async snapshot => (await Read(snapshot, reporter, "r.id = $1", id)).Single(), cancellationToken);

    private async Task<IReadOnlyList<ReportInfo>> Read(CatalogSnapshot snapshot, string? reporter, string condition, params object?[] values)
    {
        // A merge changes the place that was reported, but not always the one it redirects to.
        var rows = await snapshot.Connection.Query($"""
            select r.id, t.id, r.topic, r.text, r.reporter_name, r.reported_at, greatest(p.revision, t.revision) > r.place_revision, r.status
            from inbox.report r join catalog.place p on p.id = r.place_id join catalog.place t on t.id = coalesce(p.merged_into, p.id)
            where {condition}
            """, row => (
                Id: row.GetInt64(0), Place: row.GetGuid(1), Topic: Value<ReportTopic>(row, 2), Text: row.Optional<string>(3), ReportedBy: row.GetString(4),
                ReportedAt: row.GetFieldValue<DateTimeOffset>(5), PlaceChanged: row.GetBoolean(6), Status: Value<ReportStatus>(row, 7)),
            snapshot.CancellationToken, values);

        var editor = reporter is null;
        var decisions = (await snapshot.Connection.Query(
            "select report_id, status, note, decided_at, decided_by, revision from inbox.report_decision where report_id = any($1) order by id",
            row => (Report: row.GetInt64(0), Decision: new ReportDecision(
                Value<ReportStatus>(row, 1), row.Optional<string>(2), row.GetFieldValue<DateTimeOffset>(3),
                editor ? row.GetString(4) : null, editor && !row.IsDBNull(5) ? row.GetInt64(5) : null)),
            snapshot.CancellationToken, rows.Select(r => r.Id).ToArray())).ToLookup(d => d.Report, d => d.Decision);
        var summaries = await places.Summaries(snapshot, rows.Select(r => r.Place).Distinct());

        return [.. rows.Select(r => new ReportInfo(
            r.Id, summaries[r.Place], r.Topic, r.Text, r.ReportedBy, r.ReportedAt, r.PlaceChanged, r.Status, [.. decisions[r.Id]]))];
    }

    private static T Value<T>(NpgsqlDataReader row, int column) where T : struct, Enum =>
        Enum.Parse<T>(row.GetString(column).Replace("_", ""), ignoreCase: true);
}
