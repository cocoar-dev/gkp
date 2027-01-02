using System.Diagnostics;
using System.Reflection;
using Npgsql;

namespace Gkp.Import;

/// <param name="Id">Of the row in <c>intake.job</c>.</param>
internal sealed record Job(long Id, string Source, string Region);

/// <summary>
/// Stays and makes the deliveries the service asks for, one after the other. What is due and when, only the service decides.
/// </summary>
/// <param name="deliver">Makes a delivery and finishes its job. Gives the reason when it could not.</param>
/// <param name="readRegions">Reads the regions that can be fetched.</param>
internal sealed class Worker(
    string connectionString, Func<Job, CancellationToken, Task<string?>> deliver, Func<CancellationToken, Task<IReadOnlyList<IndexedRegion>>> readRegions)
{
    /// <summary>Of an advisory lock, so that a second worker waits.</summary>
    private const long Turn = 0x676B70_0002;

    private static readonly TimeSpan RegionsStay = TimeSpan.FromDays(1);

    private static readonly TimeSpan RegionsRetry = TimeSpan.FromHours(1);

    private DateTimeOffset _readRegionsAt = DateTimeOffset.MinValue;

    /// <summary>Between two looks for a job, and two signs of life.</summary>
    internal TimeSpan Pause { get; init; } = TimeSpan.FromSeconds(15);

    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                await using var connection = new NpgsqlConnection(connectionString);
                await connection.OpenAsync(cancellationToken);
                await using (var turn = new NpgsqlCommand($"select pg_advisory_lock({Turn})", connection) { CommandTimeout = 0 })
                {
                    await turn.ExecuteNonQueryAsync(cancellationToken);
                }

                await WorkAsync(connection, cancellationToken);
            }
            catch (NpgsqlException exception)
            {
                // Its message may name the host and the user.
                Console.Error.WriteLine($"The database does not answer as expected ({exception.SqlState ?? exception.InnerException?.GetType().Name}). Trying again ...");
            }

            await Task.Delay(Pause, cancellationToken);
        }
    }

    /// <summary>Runs one import in a process of its own: when it takes too much memory, only the import ends, and the reason is known.</summary>
    internal static async Task<string?> DeliverInProcessAsync(Job job, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!);
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet")
        {
            start.ArgumentList.Add(typeof(Worker).Assembly.Location);
        }

        foreach (var argument in (string[])[job.Source, "--region", job.Region, "--job", $"{job.Id}"])
        {
            start.ArgumentList.Add(argument);
        }

        return await RunAsync(start, Path.Combine(Path.GetTempPath(), "gkp-import"), cancellationToken);
    }

    /// <param name="room">
    /// The folder for the download, and for what DuckDB cannot keep in memory. An import that was ended from outside leaves
    /// gigabytes behind, so it is emptied before and after each one.
    /// </param>
    internal static async Task<string?> RunAsync(ProcessStartInfo start, string room, CancellationToken cancellationToken)
    {
        Empty(room);
        Directory.CreateDirectory(room);
        start.RedirectStandardError = true;
        start.WorkingDirectory = room;
        start.Environment["TMPDIR"] = room;
        using var process = Process.Start(start)!;
        try
        {
            string? last = null;
            while (await process.StandardError.ReadLineAsync(cancellationToken) is { } line)
            {
                Console.Error.WriteLine(line);
                last = string.IsNullOrWhiteSpace(line) ? last : line;
            }

            await process.WaitForExitAsync(cancellationToken);
            return process.ExitCode switch
            {
                0 => null,
                1 or 2 when last is not null => last,
                137 => "The import was ended from outside, most likely because it needed more memory than it may have.",
                var code => $"The import ended with the code {code}.",
            };
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }

            Empty(room);
        }
    }

    private static void Empty(string room)
    {
        if (Directory.Exists(room))
        {
            Directory.Delete(room, recursive: true);
        }
    }

    private async Task WorkAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        // Nobody else works, so what has begun was cut off.
        await ExecuteAsync(connection, "update intake.job set started_at = null where finished_at is null", cancellationToken);
        Console.WriteLine("Waiting for what the service asks for ...");
        while (true)
        {
            await ShowAsync(connection, cancellationToken);
            await RefreshRegionsAsync(connection, cancellationToken);
            if (await NextAsync(connection, cancellationToken) is { } job)
            {
                await MakeAsync(connection, job, cancellationToken);
            }
            else
            {
                await Task.Delay(Pause, cancellationToken);
            }
        }
    }

    private async Task MakeAsync(NpgsqlConnection connection, Job job, CancellationToken cancellationToken)
    {
        Console.WriteLine($"{DateTime.UtcNow:yyyy-MM-dd HH:mm} {job.Source} for {job.Region}");
        await ExecuteAsync(connection, "update intake.job set started_at = now() where id = $1", cancellationToken, job.Id);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var delivery = deliver(job, stop.Token);
        try
        {
            while (await Task.WhenAny(delivery, Task.Delay(Pause, cancellationToken)) != delivery)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await ShowAsync(connection, cancellationToken);
            }
        }
        catch
        {
            // Without the lock another worker could begin the same one.
            await stop.CancelAsync();
            await delivery.ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            throw;
        }

        if (await delivery is { } failure)
        {
            await ExecuteAsync(
                connection, "update intake.job set finished_at = now(), failure = $2 where id = $1 and finished_at is null", cancellationToken, job.Id, failure);
        }
    }

    private async Task RefreshRegionsAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        if (DateTimeOffset.UtcNow - _readRegionsAt < RegionsStay)
        {
            return;
        }

        try
        {
            var regions = await readRegions(cancellationToken);
            await RegionIndex.StoreAsync(connection, regions, cancellationToken);
            _readRegionsAt = DateTimeOffset.UtcNow;
            Console.WriteLine($"{regions.Count} regions can be fetched.");
        }
        catch (Exception exception) when (exception is not NpgsqlException && !cancellationToken.IsCancellationRequested)
        {
            // Those of yesterday are still good.
            _readRegionsAt = DateTimeOffset.UtcNow - RegionsStay + RegionsRetry;
            Console.Error.WriteLine($"The list of regions could not be read. {exception.Message}");
        }
    }

    private static async Task<Job?> NextAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("select id, source_key, region from intake.job where finished_at is null", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? new Job(reader.GetInt64(0), reader.GetString(1), reader.GetString(2)) : null;
    }

    private static Task ShowAsync(NpgsqlConnection connection, CancellationToken cancellationToken) => ExecuteAsync(
        connection,
        "insert into intake.tool (version, seen_at) values ($1, now()) on conflict (single) do update set version = excluded.version, seen_at = excluded.seen_at",
        cancellationToken,
        typeof(Worker).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0]);

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken, params object[] values)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var value in values)
        {
            command.Parameters.Add(new() { Value = value });
        }

        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
