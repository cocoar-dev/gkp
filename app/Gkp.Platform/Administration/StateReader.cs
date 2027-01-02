using System.Reflection;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Gkp.Platform.Hosting;
using Gkp.Platform.Identity;
using Gkp.Platform.Importing;

namespace Gkp.Platform.Administration;

internal sealed record ServiceStart(DateTimeOffset At);

/// <summary>How the service is, and what somebody should look after.</summary>
internal sealed class StateReader(
    CatalogReader catalog, SignInProbe signIn, AuthSettings auth, LoadSettings load, LoadCounter counter, ServiceStart start, ImportSettings imports,
    TimeProvider clock)
{
    // Without the commit that the build appends.
    private static readonly string Version =
        typeof(StateReader).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    /// <summary>Counting reads every place, so the number is kept until the catalog changes.</summary>
    private Tuple<long, int>? _places;

    public async Task<StateAnswer> Read(HealthSettings health, CancellationToken cancellationToken)
    {
        // Together, so that a provider that does not answer costs its time only once.
        var provider = signIn.Answers(cancellationToken);
        var (database, content, backup, sources, plan) = await catalog.Read(async snapshot => (
            await Database(snapshot), await Catalog(snapshot), await Backup(snapshot), await snapshot.Ages(clock, health.MaxAgeDays, imports),
            await ImportPlan.Read(snapshot.Connection, imports, clock.GetUtcNow(), snapshot.CancellationToken)), cancellationToken);
        var answers = await provider;

        var oldest = clock.GetUtcNow().AddHours(-health.MaxBackupAgeHours);
        List<Concern> concerns = [];
        void Check(Concern concern, bool applies)
        {
            if (applies)
            {
                concerns.Add(concern);
            }
        }

        Check(Concern.BackupMissing, backup is null);
        Check(Concern.BackupFailed, backup is { Succeeded: false });
        Check(Concern.BackupOverdue, backup?.LastSuccessAt < oldest);
        Check(Concern.SourceOverdue, sources.Any(s => s.Overdue));
        Check(Concern.SignInUnavailable, answers == false);
        var regions = plan.Regions.ToList();
        Check(Concern.ImportWaiting, regions.Any(r => r.On && r.Sources.Any(s => s.State == SourceState.Review)));
        Check(Concern.ImportFailed, regions.Any(r => r.Sources.Any(s => s.State == SourceState.Failed)));
        Check(Concern.ImportToolMissing, plan.Tool is not { Present: true } && regions.Any(r => r.On));

        return new(
            new(Version, start.At), database, content, backup, new(auth.HasProvider ? "oidc" : "development", answers), sources,
            new(load.Parallel, counter.Running, counter.Refused), concerns);
    }

    private static async Task<DatabaseInfo> Database(CatalogSnapshot snapshot) => (await snapshot.Connection.Query("""
        select split_part(current_setting('server_version'), ' ', 1), pg_database_size(current_database()), (select max(name) from public.gkp_migration)
        """, row => new DatabaseInfo(row.GetString(0), row.GetInt64(1), row.GetString(2)), snapshot.CancellationToken))[0];

    private async Task<CatalogInfo> Catalog(CatalogSnapshot snapshot)
    {
        if (_places is not { } places || places.Item1 != snapshot.Revision)
        {
            _places = places = new(snapshot.Revision, await snapshot.Connection.Scalar<int>(
                "select count(*)::int from catalog.place where merged_into is null and not withdrawn", snapshot.CancellationToken));
        }

        return (await snapshot.Connection.Query("""
            select (select created_at from catalog.revision where id = $1),
              (select count(*) from catalog.review where decision is null)::int, (select count(*) from inbox.report where status = 'open')::int
            """, row => new CatalogInfo(
                snapshot.Revision, row.Optional<DateTimeOffset?>(0), places.Item2, row.GetInt32(1), row.GetInt32(2)),
            snapshot.CancellationToken, snapshot.Revision))[0];
    }

    private static async Task<BackupInfo?> Backup(CatalogSnapshot snapshot) => (await snapshot.Connection.Query("""
        select finished_at, succeeded, size_bytes, note, (select max(finished_at) from operation.backup where succeeded)
        from operation.backup order by finished_at desc, id desc limit 1
        """, row => new BackupInfo(
            row.GetFieldValue<DateTimeOffset>(0), row.GetBoolean(1), row.Optional<long?>(2), row.Optional<string>(3), row.Optional<DateTimeOffset?>(4)),
        snapshot.CancellationToken)).SingleOrDefault();
}
