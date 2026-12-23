using System.Text.Json;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Npgsql;

namespace Gkp.Platform.Reports;

/// <summary>
/// Takes what people report about places, and what editors decide about it. Neither is a change of the catalog, so nobody waits
/// for an import here.
/// </summary>
public sealed class ReportInbox(NpgsqlDataSource database, TimeProvider clock)
{
    private const int MaxText = 1_000;

    /// <param name="reporter">The identifier of the sign-in.</param>
    /// <returns>The identifier of the report.</returns>
    public async Task<long> Add(string reporter, string name, Guid place, CreateReport request, CancellationToken cancellationToken)
    {
        var text = Text("text", request.Text);
        if (request.Topic == ReportTopic.Other && text is null)
        {
            throw ProblemException.Invalid("The topic 'other' needs a text.");
        }

        await using var connection = await database.OpenConnectionAsync(cancellationToken);
        // Whoever asks for a merged place sees the one it redirects to, and reports about that one.
        var added = await connection.Query("""
            insert into inbox.report (place_id, place_revision, topic, text, reporter, reporter_name, reported_at)
            select t.id, t.revision, $2, $3, $4, $5, $6
            from catalog.place p join catalog.place t on t.id = coalesce(p.merged_into, p.id) where p.id = $1
            returning id
            """, row => row.GetInt64(0), cancellationToken, place, Name(request.Topic), text, reporter, name, clock.GetUtcNow());
        return added is [var id] ? id : throw ProblemException.NotFound($"There is no place {place}.");
    }

    public async Task Decide(string actor, long id, DecideReport request, CancellationToken cancellationToken)
    {
        var note = Text("note", request.Note);
        await using var connection = await database.OpenConnectionAsync(cancellationToken);
        if (await Decide(connection, id, null, request.Status, note, null, actor, clock.GetUtcNow(), cancellationToken))
        {
            return;
        }

        throw await connection.Scalar<bool>("select exists (select from inbox.report where id = $1)", cancellationToken, id)
            ? ProblemException.Conflict(request.Status == ReportStatus.Open ? "The report is open already." : "Somebody decided about the report already.")
            : ProblemException.NotFound($"There is no report {id}.");
    }

    /// <summary>The change of a place settles a report about it, or about a place that was merged into it.</summary>
    internal static async Task Settle(CatalogChange change, string actor, long id, Guid place)
    {
        if (!await Decide(change.Connection, id, place, ReportStatus.Done, null, change.Revision, actor, change.Now, change.CancellationToken))
        {
            throw ProblemException.Conflict($"There is no open report {id} about this place.");
        }
    }

    internal static string Name<T>(T value) where T : struct, Enum => JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());

    /// <summary>One statement, so that of two decisions at the same time only the first one counts.</summary>
    /// <param name="place">Null when the report may be about any place.</param>
    /// <returns>False when there is no such report, or none that this decision can follow: only an open one is decided, and only a decided one opened.</returns>
    private static async Task<bool> Decide(
        NpgsqlConnection connection, long id, Guid? place, ReportStatus status, string? note, long? revision, string actor, DateTimeOffset now,
        CancellationToken cancellationToken) =>
        await connection.Execute("""
            with decided as (
              update inbox.report set status = $3
              where id = $1 and (status = 'open') <> ($3 = 'open')
                and ($2::uuid is null or place_id in (select id from catalog.place where id = $2 or merged_into = $2))
              returning id)
            insert into inbox.report_decision (report_id, status, note, revision, decided_by, decided_at)
            select id, $3, $4, $5::bigint, $6, $7 from decided
            """, cancellationToken, id, place, Name(status), note, revision, actor, now) == 1;

    private static string? Text(string what, string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : Attributes.Text(what, text, MaxText, multiline: true);
}
