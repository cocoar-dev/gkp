using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Gkp.Platform.Hosting;
using Npgsql;

namespace Gkp.Platform.Importing;

/// <summary>
/// Keeps the chosen regions up to date: asks the import tool for what is due, one delivery at a time, and publishes what comes
/// unless a finding speaks against it.
/// </summary>
internal sealed class ImportSchedule(
    NpgsqlDataSource database, DatabaseState state, BatchSealer sealer, BatchPublisher publisher, ImportSettings settings, TimeProvider clock,
    ILogger<ImportSchedule> log) : BackgroundService
{
    /// <summary>Who is responsible for what nobody released.</summary>
    public const string Actor = "import schedule";

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(20);

    private readonly SemaphoreSlim _chosen = new(0);

    /// <summary>Somebody chose a region and looks at what happens.</summary>
    public void Hurry() => _chosen.Release();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await state.Ready.WaitAsync(stoppingToken);
        while (true)
        {
            try
            {
                await Run(stoppingToken);
            }
            catch (NpgsqlException exception) when (ApiErrors.IsUnavailable(exception))
            {
                log.LogWarning("The schedule of the imports waits: the database is not available.");
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                log.LogError(exception, "The schedule of the imports could not be worked on.");
            }

            await _chosen.WaitAsync(Interval, stoppingToken);
        }
    }

    internal async Task Run(CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);
        await TakeOver(connection, cancellationToken);
        await Publish(connection, cancellationToken);
        await AskForNext(connection, cancellationToken);
    }

    private async Task TakeOver(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        foreach (var delivery in await connection.Query(
            "select b.id from intake.job j join intake.batch b on b.id = j.delivery order by j.id", row => row.GetInt64(0), cancellationToken))
        {
            try
            {
                await sealer.Seal(delivery, Actor, cancellationToken);
            }
            catch (ProblemException exception) when (exception.Status == StatusCodes.Status404NotFound)
            {
                log.LogInformation("Somebody was faster with delivery {Delivery}.", delivery);
            }
            catch (ProblemException exception)
            {
                // The delivery stays in the intake, where somebody can look at it.
                log.LogWarning("Delivery {Delivery} is not taken over: {Reason}", delivery, exception.Message);
                await connection.Execute("update intake.job set delivery = null, failure = $2 where delivery = $1", cancellationToken, delivery, exception.Message);
            }
        }
    }

    private async Task Publish(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        foreach (var batch in await connection.Query("""
            select b.id from catalog.batch b join intake.job j on j.delivery = b.intake_id
            where b.status = 'checked' and b.decided_by is null and b.failure is null order by b.id
            """, row => row.GetInt64(0), cancellationToken))
        {
            try
            {
                await publisher.Request(batch, Actor, force: false, cancellationToken);
            }
            catch (ProblemException exception)
            {
                log.LogInformation("Somebody was faster with batch {Batch}: {Reason}", batch, exception.Message);
            }
        }
    }

    private async Task AskForNext(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        // Two at once would share the memory of the tool and the patience of the sources.
        if (await connection.Scalar<bool>("""
            select exists (select from intake.job where finished_at is null) or exists (select from catalog.batch where status = 'publishing')
            """, cancellationToken))
        {
            return;
        }

        var now = clock.GetUtcNow();
        if ((await ImportPlan.Read(connection, settings, now, cancellationToken)).Next() is not { Region.Key: var region, Source: var source })
        {
            return;
        }

        // Another process of the service may have been faster.
        if (await connection.Execute(
            "insert into intake.job (region, source_key, created_at) values ($1, $2, $3) on conflict do nothing", cancellationToken, region, source, now) > 0)
        {
            log.LogInformation("{Source} is due for {Region}.", source, region);
        }
    }
}
