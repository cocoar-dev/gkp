using System.Buffers.Text;
using System.Globalization;
using System.Text;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;

namespace Gkp.Platform.Administration;

/// <summary>What was done, wherever it was noted: changes of the catalog, reports and what became of them, and decisions about batches, regions and when they are fetched.</summary>
public sealed class ActivityReader(CatalogReader catalog)
{
    private const int DefaultLimit = 50;
    private const int MaxLimit = 200;

    private static readonly string[] Kinds =
    [
        "create", "edit", "merge", "unmerge", "withdraw", "reinstate", "import", "resolve", "expire", "review",
        "report", "report_done", "report_declined", "report_open", "seal", "reject",
        "region_on", "region_off", "region_now", "schedule_on", "schedule_off",
    ];

    /// <summary>The origin tells apart what has the same time and the same number. The names of places are only looked up for one page.</summary>
    private const string Page = """
        with done as (
          select created_at as at, 0 as origin, id, actor, action as kind, note, place_id, id as revision, null::bigint as report, null::bigint as batch
          from catalog.revision
          union all
          select reported_at, 1, id, reporter_name, 'report', text, place_id, null, id, null from inbox.report
          union all
          select d.decided_at, 2, d.id, d.decided_by, 'report_' || d.status, d.note, r.place_id, d.revision, d.report_id, null
          from inbox.report_decision d join inbox.report r on r.id = d.report_id
          union all
          select sealed_at, 3, id, sealed_by, 'seal', concat_ws(' ', source_key, release, region), null, null, null, id from catalog.batch
          union all
          select rejected_at, 4, id, decided_by, 'reject', decision_note, null, null, null, id from catalog.batch where rejected_at is not null
          union all
          select at, 5, id, actor, 'region_' || action, concat_ws(' ', source_key, region), null, null, null, null from intake.choice
          union all
          select at, 6, id, actor, case when paused then 'schedule_off' else 'schedule_on' end,
            format('%s %sd %s–%s %s', source_key, days, to_char(opens, 'HH24:MI'), to_char(closes, 'HH24:MI'), zone), null, null, null, null
          from intake.schedule),
        page as (
          select * from done
          where ($1::text is null or actor = $1) and kind = any(coalesce($2::text[], array[kind]))
            and ($3::timestamptz is null or (at, origin, id) < ($3, $4::int, $5::bigint))
          order by at desc, origin desc, id desc limit $6)
        select d.at, d.origin, d.id, d.actor, d.kind, d.note, t.id, t.name, d.revision, d.report, coalesce(d.batch, b.id)
        from page d
          left join catalog.place p on p.id = d.place_id left join catalog.place t on t.id = coalesce(p.merged_into, p.id)
          left join catalog.batch b on d.origin = 0 and b.published_revision = d.revision
        order by d.at desc, d.origin desc, d.id desc
        """;

    /// <param name="editor">Nobody checked a report, so only editors read what it says and what was answered.</param>
    public Task<ActivityAnswer> Read(int? limit, string? before, string? actor, string? kind, bool editor, CancellationToken cancellationToken)
    {
        var kinds = string.IsNullOrWhiteSpace(kind) ? null : kind.Split(',', StringSplitOptions.TrimEntries);
        if (kinds?.All(Kinds.Contains) == false)
        {
            throw ProblemException.Invalid($"'kind' must be one or more of {string.Join(", ", Kinds)}, separated by commas.");
        }

        if (limit is <= 0 or > MaxLimit)
        {
            throw ProblemException.Invalid($"'limit' must be from 1 to {MaxLimit}.");
        }

        var most = limit ?? DefaultLimit;
        var last = Cursor.Parse(before);
        return catalog.Read(async snapshot =>
        {
            // One more than asked for says whether there is another page.
            var rows = await snapshot.Connection.Query(Page, row =>
            {
                var at = row.GetFieldValue<DateTimeOffset>(0);
                var origin = row.GetInt32(1);
                return (Cursor: new Cursor(at, origin, row.GetInt64(2)), Item: new ActivityItem(
                    at, row.GetString(3), row.GetString(4), editor || origin is not (1 or 2) ? row.Optional<string>(5) : null,
                    row.IsDBNull(6) ? null : new(row.GetGuid(6), row.GetString(7)), row.Optional<long?>(8), row.Optional<long?>(9), row.Optional<long?>(10)));
            }, snapshot.CancellationToken, string.IsNullOrWhiteSpace(actor) ? null : actor, kinds, last?.At, last?.Origin, last?.Id, most + 1);
            return new ActivityAnswer([.. rows.Take(most).Select(r => r.Item)], rows.Count > most ? rows[most - 1].Cursor.ToString() : null);
        }, cancellationToken);
    }

    /// <summary>The last item of a page. The next page begins after it, also when others have the same time.</summary>
    private sealed record Cursor(DateTimeOffset At, int Origin, long Id)
    {
        public static Cursor? Parse(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            try
            {
                var parts = Encoding.ASCII.GetString(Base64Url.DecodeFromChars(text)).Split(' ')
                    .Select(part => long.Parse(part, NumberStyles.None, CultureInfo.InvariantCulture)).ToArray();
                if (parts is [var ticks, var origin and <= int.MaxValue, var id] && ticks <= DateTimeOffset.MaxValue.Ticks)
                {
                    return new(new(ticks, TimeSpan.Zero), (int)origin, id);
                }
            }
            catch (Exception exception) when (exception is FormatException or OverflowException)
            {
            }

            throw ProblemException.Invalid("'before' must be the 'next' of an answer.");
        }

        public override string ToString() =>
            Base64Url.EncodeToString(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{At.UtcTicks} {Origin} {Id}")));
    }
}
