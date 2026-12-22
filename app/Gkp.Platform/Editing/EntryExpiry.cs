using Gkp.Platform.Catalog;
using Gkp.Platform.Hosting;
using Npgsql;

namespace Gkp.Platform.Editing;

/// <summary>Looks once a minute for entries whose time is over.</summary>
internal sealed class EntryExpiry(NpgsqlDataSource database, DatabaseState state, PlaceEditor editor, TimeProvider clock, ILogger<EntryExpiry> log)
    : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await state.Ready.WaitAsync(stoppingToken);
        using var timer = new PeriodicTimer(Interval, clock);
        do
        {
            try
            {
                await Run(stoppingToken);
            }
            catch (NpgsqlException exception) when (Api.ApiErrors.IsUnavailable(exception))
            {
                log.LogWarning("Expired entries wait: the database is not available.");
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                log.LogError(exception, "Expired entries could not be ended.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    internal async Task Run(CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);
        // A change would take the lock and a revision for nothing.
        if (await connection.Scalar<bool>(
            "select exists (select from catalog.entry where retracted_revision is null and valid_until <= $1)", cancellationToken, clock.GetUtcNow()))
        {
            log.LogInformation("{Count} entries expired.", await editor.Expire(cancellationToken));
        }
    }
}
