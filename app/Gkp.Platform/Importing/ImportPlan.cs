using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Gkp.Platform.Hosting;
using Npgsql;

namespace Gkp.Platform.Importing;

/// <summary>
/// What is known about the imports of each region at one moment, and what follows from it: what each of them does, and what to
/// fetch next. It decides the same for the schedule that asks for a delivery and for the page that explains it.
/// </summary>
internal sealed class ImportPlan
{
    /// <summary>After a failure. Most of them are a source that is away for some hours.</summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromHours(6);

    /// <summary>A tool that works says so four times a minute.</summary>
    private static readonly TimeSpan ToolPatience = TimeSpan.FromMinutes(3);

    private readonly IReadOnlyList<Region> _regions;
    private readonly DateTimeOffset _now;

    private ImportPlan(
        IReadOnlyList<Region> regions, ToolInfo? tool, IReadOnlyDictionary<string, SourceSchedule> schedules, DateTimeOffset now) =>
        (_regions, Tool, Schedules, _now) = (regions, tool, schedules, now);

    /// <summary>Null when none was ever there.</summary>
    public ToolInfo? Tool { get; }

    /// <summary>In the order in which the sources have their turn.</summary>
    public IReadOnlyDictionary<string, SourceSchedule> Schedules { get; }

    public IEnumerable<RegionInfo> Regions => _regions.Select(Describe);

    public static async Task<ImportPlan> Read(NpgsqlConnection connection, ImportSettings settings, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var regions = (await connection.Query("""
            select coalesce(r.key, k.key), r.name, r.countries, coalesce(r.part, false), coalesce(chosen.action = 'on', false), chosen.actor, chosen.at
            from intake.region r
              full join (select region as key from catalog.coverage union select region from intake.choice where region is not null) k on k.key = r.key
              left join lateral (
                select action, actor, at from intake.choice c where c.region = coalesce(r.key, k.key) and action <> 'now' order by id desc limit 1) chosen on true
            order by 1
            """, row => new Region(
                row.GetString(0), row.Optional<string>(1), row.Optional<string[]>(2) ?? [], row.GetBoolean(3), row.GetBoolean(4),
                row.Optional<string>(5), row.Optional<DateTimeOffset?>(6)), cancellationToken)).ToDictionary(r => r.Key);

        foreach (var (name, source, at) in await connection.Query(
            "select region, source_key, max(at) from intake.choice where action = 'now' group by region, source_key",
            row => (row.Optional<string>(0), row.Optional<string>(1), row.GetFieldValue<DateTimeOffset>(2)), cancellationToken))
        {
            // Who asked for all regions meant those that were chosen then.
            foreach (var region in name is null ? regions.Values.Where(r => r.On && r.ChosenAt <= at) : [regions[name]])
            {
                foreach (var asked in source is null ? ImportSettings.Sources : [source])
                {
                    region.Of(asked).AskedAt = Later(region.Of(asked).AskedAt, at);
                }
            }
        }

        foreach (var (region, source, published) in await connection.Query(
            "select region, source_key, batch_id, release, record_count, retrieved_at from catalog.coverage",
            row => (row.GetString(0), row.GetString(1), new Published(row.GetInt64(2), row.GetString(3), row.GetInt32(4), row.GetFieldValue<DateTimeOffset>(5))),
            cancellationToken))
        {
            regions[region].Of(source).Published = published;
        }

        foreach (var (region, source, job) in await connection.Query("""
            select distinct on (j.region, j.source_key) j.region, j.source_key, j.started_at, j.finished_at, j.failure, i.id is not null, b.status, j.created_at
            from intake.job j left join intake.batch i on i.id = j.delivery left join catalog.batch b on b.intake_id = j.delivery
            order by j.region, j.source_key, j.id desc
            """, row => (row.GetString(0), row.GetString(1), new LastJob(
                row.Optional<DateTimeOffset?>(2), row.Optional<DateTimeOffset?>(3), row.Optional<string>(4), row.GetBoolean(5), row.Optional<string>(6),
                row.GetFieldValue<DateTimeOffset>(7))),
            cancellationToken))
        {
            if (regions.TryGetValue(region, out var known))
            {
                known.Of(source).Job = job;
            }
        }

        // An older one that nobody decided about is out of date, and holds nothing up.
        foreach (var (region, source, batch) in await connection.Query("""
            select distinct on (b.region, b.source_key) b.region, b.source_key, b.id, b.status, b.failure, b.decided_by is null and j.id is not null
            from catalog.batch b left join intake.job j on j.delivery = b.intake_id
              left join catalog.coverage c on c.region = b.region and c.source_key = b.source_key
            where b.status in ('checked', 'blocked', 'publishing') and (c.batch_id is null or b.id > c.batch_id)
            order by b.region, b.source_key, b.id desc
            """, row => (row.GetString(0), row.GetString(1), new OpenBatch(row.GetInt64(2), row.GetString(3), row.Optional<string>(4), row.GetBoolean(5))), cancellationToken))
        {
            if (regions.TryGetValue(region, out var known))
            {
                known.Of(source).Batch = batch;
            }
        }

        var tool = (await connection.Query("select version, seen_at from intake.tool", row => (row.GetString(0), row.GetFieldValue<DateTimeOffset>(1)), cancellationToken))
            .Select(t => new ToolInfo(t.Item1, t.Item2, now - t.Item2 < ToolPatience)).SingleOrDefault();
        return new([.. regions.Values], tool, await SourceSchedule.Read(connection, settings, cancellationToken), now);
    }

    /// <summary>What to ask for now, or null.</summary>
    public UpcomingRun? Next() => Upcoming().FirstOrDefault(next => next.At <= _now);

    /// <summary>
    /// What will be asked for, in the order of its turn and with the earliest moment. Somebody waits for what is new, and the rest
    /// waits for the hours of its source. What is due gets all its sources before the next region has its turn.
    /// </summary>
    public IReadOnlyList<UpcomingRun> Upcoming()
    {
        var order = Schedules.Keys.ToList();
        var turns = (
            from region in _regions
            from source in order
            let due = DueAt(region, source)
            where due is not null && !IsHeldUp(region.Of(source))
            let urgent = IsUrgent(region, source)
            let earliest = due.Value > _now ? due.Value : _now
            select (Region: region, Source: source, Due: due.Value, Urgent: urgent, At: urgent ? earliest : Schedules[source].NextOpening(earliest))).ToList();
        var now = turns.Where(t => t.At <= _now).GroupBy(t => t.Region)
            .OrderByDescending(r => r.Any(t => t.Urgent)).ThenBy(r => r.Min(t => t.Due)).ThenBy(r => r.Key.Key, StringComparer.Ordinal)
            .SelectMany(r => r);
        var later = turns.Where(t => t.At > _now)
            .OrderBy(t => t.At).ThenByDescending(t => t.Urgent).ThenBy(t => t.Due).ThenBy(t => t.Region.Key, StringComparer.Ordinal).ThenBy(t => order.IndexOf(t.Source));
        return [.. now.Concat(later).Select(t => new UpcomingRun(t.Source, new(t.Region.Key, t.Region.Name, t.Region.Countries, t.Region.Part), t.At))];
    }

    private RegionInfo Describe(Region region)
    {
        var sources = Schedules.Keys.Union(region.Sources.Keys)
            .Select(source => (Key: source, Is: region.Of(source), State: StateOf(region, source)))
            .Where(s => s.State != SourceState.Missing)
            .Select(s => new RegionSource(
                s.Key, s.State, s.Is.Published?.Records, s.Is.Published?.Release, s.Is.Published?.RetrievedAt, DueAt(region, s.Key),
                s.State is SourceState.Review ? s.Is.Batch!.Id : null,
                s.State switch { SourceState.Review => s.Is.Batch!.Failure, SourceState.Failed => s.Is.Job!.Failure, _ => null }))
            .ToList();
        bool Any(params SourceState[] states) => sources.Any(s => states.Contains(s.State));
        var state = Any(SourceState.Review, SourceState.Failed) ? RegionState.Attention
            : Any(SourceState.Running, SourceState.Publishing) ? RegionState.Running
            : Any(SourceState.Waiting) ? RegionState.Waiting
            : region.On ? RegionState.Current
            : sources.Count > 0 ? RegionState.Imported
            : RegionState.Available;
        return new(
            region.Key, region.Name, region.Countries, region.Part, region.Name is not null, region.On, region.ChosenBy, region.ChosenAt, state, sources);
    }

    private SourceState StateOf(Region region, string source)
    {
        var facts = region.Of(source);
        return facts switch
        {
            { Job: { FinishedAt: null, StartedAt: null } } => SourceState.Waiting,
            { Job.FinishedAt: null, Job: not null } => SourceState.Running,
            { Job.IsInIntake: true } or { Batch.IsOnItsWay: true } => SourceState.Publishing,
            { Batch: not null } => SourceState.Review,
            { Job: { Failure: not null } job } when region.On && !(facts.Published?.RetrievedAt > job.StartedAt) => SourceState.Failed,
            _ when DueAt(region, source) <= _now => SourceState.Waiting,
            { Published: not null } => SourceState.Current,
            // It comes as soon as OpenStreetMap is there.
            _ when region is { On: true, Name: not null } && Interval(source) is not null && facts.Job is null => SourceState.Waiting,
            _ => SourceState.Missing,
        };
    }

    /// <summary>Null when nothing will be fetched.</summary>
    private DateTimeOffset? DueAt(Region region, string source)
    {
        var (published, job, asked) = (region.Of(source).Published, region.Of(source).Job, region.Of(source).AskedAt);
        if (!region.On || region.Name is null || Interval(source) is not { } interval
            // It only asks for what OpenStreetMap names, and adds it to the places that are there.
            || (source == ImportSettings.Wikidata && region.Of(ImportSettings.Osm).Published is null))
        {
            return null;
        }

        var due = IsUrgent(region, source) ? Later(region.ChosenAt, asked) : published!.RetrievedAt + interval;
        // Both by the clock of the service. The start is by the one of the database, which may be behind.
        if (job?.FinishedAt is not { } finished || asked > job.CreatedAt)
        {
            return due;
        }

        return job switch
        {
            { Failure: not null } => Later(due, finished + RetryDelay),
            // Somebody did not want it. The next one may be better.
            { BatchStatus: "rejected" } => Later(due, finished + interval),
            _ => due,
        };
    }

    /// <summary>The region has nothing of the source yet, or somebody asked for it.</summary>
    private static bool IsUrgent(Region region, string source) =>
        region.Of(source).Published is not { } published || region.Of(source).AskedAt > published.RetrievedAt;

    private TimeSpan? Interval(string source) => Schedules.TryGetValue(source, out var schedule) ? schedule.Interval : null;

    /// <summary>A delivery that nobody has decided about yet.</summary>
    private static bool IsHeldUp(Source source) => source.Batch is not null || source.Job is { IsInIntake: true } or { FinishedAt: null };

    private static DateTimeOffset? Later(DateTimeOffset? one, DateTimeOffset? other) => one > other || other is null ? one : other;

    private sealed record Region(
        string Key, string? Name, string[] Countries, bool Part, bool On, string? ChosenBy, DateTimeOffset? ChosenAt)
    {
        public Dictionary<string, Source> Sources { get; } = [];

        public Source Of(string source) => Sources.TryGetValue(source, out var known) ? known : Sources[source] = new();
    }

    private sealed class Source
    {
        public Published? Published { get; set; }

        public LastJob? Job { get; set; }

        public OpenBatch? Batch { get; set; }

        /// <summary>When somebody last asked for it, whatever the schedule says.</summary>
        public DateTimeOffset? AskedAt { get; set; }
    }

    private sealed record Published(long Batch, string Release, int Records, DateTimeOffset RetrievedAt);

    /// <param name="IsInIntake">Delivered, and not taken over yet.</param>
    private sealed record LastJob(DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt, string? Failure, bool IsInIntake, string? BatchStatus, DateTimeOffset CreatedAt);

    /// <param name="IsOurs">From a job, and nobody has touched it.</param>
    private sealed record OpenBatch(long Id, string Status, string? Failure, bool IsOurs)
    {
        public bool IsOnItsWay => Status == "publishing" || (Status == "checked" && IsOurs && Failure is null);
    }
}
