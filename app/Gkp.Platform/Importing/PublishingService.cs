using Gkp.Platform.Hosting;
using Npgsql;

namespace Gkp.Platform.Importing;

/// <summary>
/// Publishes the queued batches one after the other. The queue is in the database, so what a stopped service left behind is
/// taken up by the next one.
/// </summary>
internal sealed class PublishingService(BatchPublisher publisher, DatabaseState state, ILogger<PublishingService> log) : BackgroundService
{
    /// <summary>Another process may have queued something and ended.</summary>
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await state.Ready.WaitAsync(stoppingToken);
        while (true)
        {
            var delay = Interval;
            try
            {
                foreach (var batch in await publisher.Queue(stoppingToken))
                {
                    await publisher.Publish(batch, stoppingToken);
                }
            }
            catch (NpgsqlException exception) when (Api.ApiErrors.IsUnavailable(exception))
            {
                log.LogWarning("Imports wait: the database is not available.");
                delay = RetryDelay;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                log.LogError(exception, "The queue of imports could not be worked on.");
            }

            await publisher.WaitForRequest(delay, stoppingToken);
        }
    }
}
