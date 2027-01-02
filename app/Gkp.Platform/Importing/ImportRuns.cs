using System.Globalization;
using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Gkp.Platform.Hosting;
using Npgsql;

namespace Gkp.Platform.Importing;

/// <summary>The imports the service asked for, what comes next, and when each source is fetched.</summary>
internal sealed class ImportRuns(
    CatalogReader catalog, NpgsqlDataSource database, ImportSchedule schedule, ImportSettings settings, TimeProvider clock)
{
    private const int DefaultLimit = 50;
    private const int MaxLimit = 200;
    private const int MaxDays = 3650;
    private const string Clock = "HH:mm";

    /// <summary>Of what comes next. Further ahead it is a guess.</summary>
    private const int Ahead = 8;

    private static readonly RunState[] Open = [RunState.Waiting, RunState.Running, RunState.Publishing];

    public Task<RunsAnswer> All(int? limit, long? before, string? source, string? region, string? state, CancellationToken cancellationToken)
    {
        if (limit is <= 0 or > MaxLimit)
        {
            throw ProblemException.Invalid($"'limit' must be from 1 to {MaxLimit}.");
        }

        var states = string.IsNullOrWhiteSpace(state) ? null : state.Split(',', StringSplitOptions.TrimEntries).Select(name =>
            Enum.TryParse<RunState>(name, ignoreCase: true, out var known) && !char.IsAsciiDigit(name[0]) ? known : throw ProblemException.Invalid(
                $"'state' must be one or more of {string.Join(", ", Enum.GetNames<RunState>()).ToLowerInvariant()}, separated by commas.")).ToArray();
        var most = limit ?? DefaultLimit;
        return catalog.Read(async snapshot =>
        {
            // One more than asked for says whether there is another page.
            var runs = await Read(snapshot, most + 1, before, Given(source), Given(region), states);
            return new RunsAnswer([.. runs.Take(most)], runs.Count > most ? runs[most - 1].Id : null);
        }, cancellationToken);
    }

    public Task<ScheduleAnswer> Schedule(CancellationToken cancellationToken) => catalog.Read(async snapshot =>
    {
        var plan = await ImportPlan.Read(snapshot.Connection, settings, clock.GetUtcNow(), snapshot.CancellationToken);
        var upcoming = plan.Upcoming();
        return new ScheduleAnswer(
            plan.Tool, await Read(snapshot, MaxLimit, null, null, null, Open), [.. upcoming.Take(Ahead)], upcoming.Count,
            [.. plan.Schedules.Select(s => new ScheduleInfo(
                s.Key, s.Value.Days, s.Value.Paused, Text(s.Value.From), Text(s.Value.Until), s.Value.Zone.Id, s.Value.ChangedBy, s.Value.ChangedAt,
                upcoming.Where(u => u.Source == s.Key).Min(u => (DateTimeOffset?)u.At)))]);
    }, cancellationToken);

    public async Task<ScheduleAnswer> Change(string source, ChangeSchedule request, string actor, CancellationToken cancellationToken)
    {
        RequireKnown(source);
        if (request.Days is < 1 or > MaxDays)
        {
            throw ProblemException.Invalid($"'days' must be from 1 to {MaxDays}.");
        }

        var (from, until) = (Time(request.From, "from"), Time(request.Until, "until"));
        if (string.IsNullOrEmpty(request.Zone) || !TimeZoneInfo.TryFindSystemTimeZoneById(request.Zone, out var zone))
        {
            throw ProblemException.Invalid("'zone' must be a time zone such as Europe/Vienna.");
        }

        await using (var connection = await database.OpenConnectionAsync(cancellationToken))
        {
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            var now = (await SourceSchedule.Read(connection, settings, cancellationToken))[source];
            if (now with { ChangedBy = null, ChangedAt = null } != new SourceSchedule(request.Days, request.Paused, from, until, zone))
            {
                await connection.Execute("""
                    insert into intake.schedule (source_key, days, paused, opens, closes, zone, actor, at) values ($1, $2, $3, $4, $5, $6, $7, $8)
                    """, cancellationToken, source, request.Days, request.Paused, from, until, zone.Id, actor, clock.GetUtcNow());
                // The plan decides anew. What has begun comes to its end.
                await connection.Execute("delete from intake.job where source_key = $1 and started_at is null", cancellationToken, source);
            }

            await transaction.CommitAsync(CancellationToken.None);
        }

        schedule.Hurry();
        return await Schedule(cancellationToken);
    }

    /// <summary>Fetches a source anew as soon as it is its turn, of one region or of all that are kept up to date.</summary>
    public async Task<ScheduleAnswer> Start(StartRun request, string actor, CancellationToken cancellationToken)
    {
        RequireKnown(request.Source);
        var region = Given(request.Region);
        var plan = await catalog.Read(s => ImportPlan.Read(s.Connection, settings, clock.GetUtcNow(), s.CancellationToken), cancellationToken);
        if (plan.Schedules[request.Source].Paused)
        {
            throw ProblemException.Conflict("The source is paused.");
        }

        if (!plan.Regions.Any(r => r.On && (region is null || r.Key == region)))
        {
            throw ProblemException.Conflict(region is null ? "No region is kept up to date." : "The region is not kept up to date.");
        }

        await using (var connection = await database.OpenConnectionAsync(cancellationToken))
        {
            await connection.Execute(
                "insert into intake.choice (region, source_key, action, actor, at) values ($1, $2, 'now', $3, $4)", cancellationToken,
                region, request.Source, actor, clock.GetUtcNow());
        }

        schedule.Hurry();
        return await Schedule(cancellationToken);
    }

    private static Task<List<RunInfo>> Read(CatalogSnapshot snapshot, int limit, long? before, string? source, string? region, RunState[]? states) =>
        snapshot.Connection.Query("""
            with run as (
              select j.*, b.id as batch, b.release, coalesce(b.record_count, i.record_count) as records, b.findings, b.result,
                coalesce(b.report, i.report) as report, coalesce(j.failure, b.failure) as reason,
                case
                  when j.finished_at is null then case when j.started_at is null then 'waiting' else 'running' end
                  when j.failure is not null then 'failed'
                  when b.status in ('published', 'rejected') then b.status
                  when i.id is not null or b.status = 'publishing' or b.status = 'checked' and b.decided_by is null and b.failure is null then 'publishing'
                  when exists (select from catalog.coverage c where c.region = j.region and c.source_key = j.source_key and c.batch_id > b.id) then 'outdated'
                  else 'review'
                end as state
              from intake.job j left join intake.batch i on i.id = j.delivery left join catalog.batch b on b.intake_id = j.delivery)
            select run.id, run.source_key, run.region, r.name, r.countries, coalesce(r.part, false), run.state, run.created_at, run.started_at, run.finished_at,
              run.release, run.records, run.batch, run.findings, run.result, run.report, run.reason
            from run left join intake.region r on r.key = run.region
            where ($2::bigint is null or run.id < $2) and ($3::text is null or run.source_key = $3) and ($4::text is null or run.region = $4)
              and ($5::text[] is null or run.state = any($5))
            order by run.id desc limit $1
            """, row => new RunInfo(
                row.GetInt64(0), row.GetString(1), new(row.GetString(2), row.Optional<string>(3), row.Optional<string[]>(4) ?? [], row.GetBoolean(5)),
                Enum.Parse<RunState>(row.GetString(6), ignoreCase: true), row.GetFieldValue<DateTimeOffset>(7),
                row.Optional<DateTimeOffset?>(8), row.Optional<DateTimeOffset?>(9), row.Optional<string>(10), row.Optional<int?>(11), row.Optional<long?>(12),
                row.IsDBNull(13) ? [] : row.GetFieldValue<JsonElement>(13).Deserialize<Finding[]>(CatalogEngine.Json)!,
                row.IsDBNull(14) ? null : row.GetFieldValue<JsonElement>(14).Deserialize<BatchResult>(CatalogEngine.Json),
                row.Optional<string[]>(15) ?? [], row.Optional<string>(16)),
            snapshot.CancellationToken, limit, before, source, region, states?.Select(s => s.ToString().ToLowerInvariant()).ToArray());

    private static void RequireKnown(string? source)
    {
        if (source is null || !ImportSettings.Sources.Contains(source))
        {
            throw ProblemException.NotFound($"The service does not fetch a source '{source}'.");
        }
    }

    private static string? Given(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    private static string Text(TimeOnly time) => time.ToString(Clock, CultureInfo.InvariantCulture);

    private static TimeOnly Time(string? text, string name) =>
        TimeOnly.TryParseExact(text, Clock, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time : throw ProblemException.Invalid($"'{name}' must be a time such as 22:00.");
}
