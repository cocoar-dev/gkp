using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Npgsql;

namespace Gkp.Platform.Hosting;

/// <summary>Runs a command with the code of the service but without its web server.</summary>
internal static class CommandLine
{
    /// <summary>Who is responsible for a change that a command makes.</summary>
    public const string Actor = "command line";

    /// <param name="command">Runs on a migrated database and gives the exit code.</param>
    public static async Task<int> Run(Func<IServiceProvider, CancellationToken, Task<int>> command, TextWriter output)
    {
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };
        try
        {
            var builder = Host.CreateApplicationBuilder();
            builder.Services.AddSettings();
            builder.Services.AddLog().AddCatalog();
            using var host = builder.Build();
            await Migrator.Migrate(
                host.Services.GetRequiredService<NpgsqlDataSource>(), host.Services.GetRequiredService<IReadOnlyList<Migration>>(), stop.Token);
            return await command(host.Services, stop.Token);
        }
        catch (Exception exception) when (exception is ProblemException or MigrationException or InvalidOperationException)
        {
            await output.WriteLineAsync($"Failed. {exception.Message}");
        }
        catch (NpgsqlException exception) when (ApiErrors.IsUnavailable(exception))
        {
            // The message would name host and user.
            await output.WriteLineAsync($"Failed. The database is not available ({exception.SqlState ?? exception.InnerException?.GetType().Name}).");
        }
        catch (OperationCanceledException)
        {
            await output.WriteLineAsync("Cancelled, and nothing changed. A batch that was being published stays in the queue of the service.");
        }

        return 1;
    }
}
