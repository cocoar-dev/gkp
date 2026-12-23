using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Gkp.Platform.Hosting;
using Npgsql;

namespace Gkp.Platform.Administration;

/// <summary>Writes once a minute and at the end who used the service. It is no change of the catalog and never waits for one.</summary>
internal sealed class UsageRecording(
    NpgsqlDataSource database, DatabaseState state, UsageCounter counter, TimeProvider clock, ILogger<UsageRecording> log) : BackgroundService
{
    /// <summary>How long the numbers of a day are kept, and a connection that nobody uses.</summary>
    internal const int KeptDays = 90;

    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    /// <summary>How long the end of the service waits for a database that may be away.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _turn = new(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, clock);
        try
        {
            await state.Ready.WaitAsync(stoppingToken);
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await TryWrite(Timeout.InfiniteTimeSpan, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (state.IsReady)
        {
            // The web server stopped before, so nobody counts any more.
            await TryWrite(Patience, CancellationToken.None);
        }
    }

    private async Task TryWrite(TimeSpan patience, CancellationToken cancellationToken)
    {
        try
        {
            await Write().WaitAsync(patience, cancellationToken);
        }
        catch (Exception exception) when (exception is TimeoutException || (exception is NpgsqlException failure && ApiErrors.IsUnavailable(failure)))
        {
            log.LogWarning("Who uses the service is not written yet: the database is not available.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            log.LogError(exception, "Who uses the service could not be written.");
        }
    }

    /// <summary>Takes no token: it is short, and cut off in the middle nobody would know what was written.</summary>
    internal async Task Write()
    {
        await _turn.WaitAsync();
        try
        {
            var (counted, missed) = counter.Take();
            var written = 0;
            try
            {
                if (missed > 0)
                {
                    log.LogWarning("{Count} requests are missing in the numbers of who uses the service: there are too many callers to keep.", missed);
                }

                await using var connection = await database.OpenConnectionAsync();
                foreach (var (key, usage) in counted)
                {
                    await Write(connection, key, usage);
                    written++;
                }

                var kept = clock.GetUtcNow().AddDays(-KeptDays);
                await connection.Execute("delete from access.use where day < $1", default, DateOnly.FromDateTime(kept.UtcDateTime));
                await connection.Execute("delete from access.connection where last_at < $1", default, kept);
            }
            finally
            {
                counter.Settle(counted, written);
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    private async Task Write(NpgsqlConnection connection, UsageKey key, Usage usage)
    {
        try
        {
            // The token of an agent holds only a part of what the person may. It counts as long as there is no other.
            await connection.Execute("""
                with own as (select max(last_at) as last_at from access.use where identifier = $1 and way <> 'agent'),
                caller as (
                  insert into access.caller as c (identifier, name, permissions, interactive, first_at, last_at) values ($1, $2::text, $3, $4 <> 'api', $5, $6)
                  on conflict (identifier) do update set
                    name = case when excluded.last_at >= c.last_at then coalesce(excluded.name, c.name) else coalesce(c.name, excluded.name) end,
                    permissions = case when excluded.last_at >= (
                      select case when $4 = 'agent' then case when own.last_at is null then c.last_at else 'infinity' end else coalesce(own.last_at, '-infinity') end from own)
                      then excluded.permissions else c.permissions end,
                    interactive = c.interactive or excluded.interactive,
                    first_at = least(c.first_at, excluded.first_at),
                    last_at = greatest(c.last_at, excluded.last_at)),
                connection as (
                  insert into access.connection as n (id, client, last_at) select $10, $7, $6 where $10::text is not null
                  on conflict (id) do update set client = coalesce(excluded.client, n.client), last_at = greatest(n.last_at, excluded.last_at))
                insert into access.use as u (identifier, way, client, day, requests, last_at) values ($1, $4, $7::text, $8, $9, $6)
                on conflict (identifier, way, client, day) do update set
                  requests = u.requests + excluded.requests, last_at = greatest(u.last_at, excluded.last_at)
                """, default,
                key.Identifier, usage.Name, usage.Permissions.ToArray(), key.Way, usage.FirstAt, usage.LastAt, key.Client, key.Day, usage.Requests, key.Connection);
        }
        catch (PostgresException exception) when (!ApiErrors.IsUnavailable(exception))
        {
            // It would fail again, and all others would wait behind it.
            log.LogError("The use of one caller could not be written ({State}).", exception.SqlState);
        }
    }
}
