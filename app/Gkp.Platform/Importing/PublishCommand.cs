using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Gkp.Platform.Hosting;
using Npgsql;

namespace Gkp.Platform.Importing;

/// <summary>Seals and publishes a delivery from the command line, with the code of the service but without its web server.</summary>
internal static class PublishCommand
{
    private const string Actor = "command line";

    private const string Usage = """
        Usage: dotnet Gkp.Platform.dll publish --source <key> --region <name> [--force]

        Seals the latest complete delivery of the region and publishes it. Without a new delivery it takes the latest
        batch that is neither published nor rejected.

          --force  Publish although the findings forbid it

        ConnectionStrings__Catalog holds the connection string of PostgreSQL.
        """;

    /// <returns>0 when the batch is published, 1 when not, 2 when the arguments are wrong.</returns>
    public static async Task<int> Run(string[] args, TextWriter output)
    {
        string? source = null, region = null;
        var force = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--source" when source is null && i + 1 < args.Length:
                    source = args[++i];
                    break;
                case "--region" when region is null && i + 1 < args.Length:
                    region = args[++i];
                    break;
                case "--force":
                    force = true;
                    break;
                default:
                    await output.WriteLineAsync($"Not understood: {args[i]}\n\n{Usage}");
                    return 2;
            }
        }

        if (source is null || region is null)
        {
            await output.WriteLineAsync(Usage);
            return 2;
        }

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
            return await Publish(host.Services, source, region, force, output, stop.Token);
        }
        catch (Exception exception) when (exception is ProblemException or MigrationException or InvalidOperationException)
        {
            await output.WriteLineAsync($"Not published. {exception.Message}");
        }
        catch (NpgsqlException exception) when (ApiErrors.IsUnavailable(exception))
        {
            // The message would name host and user.
            await output.WriteLineAsync($"Not published. The database is not available ({exception.SqlState ?? exception.InnerException?.GetType().Name}).");
        }
        catch (OperationCanceledException)
        {
            await output.WriteLineAsync("Cancelled. A batch that was being published stays in the queue of the service.");
        }

        return 1;
    }

    private static async Task<int> Publish(
        IServiceProvider services, string source, string region, bool force, TextWriter output, CancellationToken cancellationToken)
    {
        var database = services.GetRequiredService<NpgsqlDataSource>();
        await Migrator.Migrate(database, services.GetRequiredService<IReadOnlyList<Migration>>(), cancellationToken);

        var publisher = services.GetRequiredService<BatchPublisher>();
        var batches = services.GetRequiredService<BatchReader>();
        var delivery = (await batches.Intake(cancellationToken)).FirstOrDefault(i => i.Complete && i.Source == source && i.Region == region);
        var id = delivery is not null
            ? await services.GetRequiredService<BatchSealer>().Seal(delivery.Id, Actor, cancellationToken)
            : (await batches.All(cancellationToken)).FirstOrDefault(b => b.Source == source && b.Region == region
                && b.Status is BatchStatus.Checked or BatchStatus.Blocked or BatchStatus.Publishing)?.Id
                ?? throw ProblemException.NotFound($"There is no complete delivery of {source} for {region}.");

        var batch = await batches.One(id, cancellationToken);
        await output.WriteLineAsync($"Batch {id}: {source} {batch.Release} {region}, {batch.Records} records.");
        foreach (var finding in batch.Findings)
        {
            await output.WriteLineAsync($"  {finding.Severity} {finding.Code} {finding.Count} {finding.Detail}");
        }

        if (batch.Status != BatchStatus.Publishing)
        {
            await publisher.Request(id, Actor, force, cancellationToken);
        }

        // A running service may take it out of the queue first. Then this waits for the service.
        await publisher.Publish(id, cancellationToken);
        batch = await batches.One(id, cancellationToken);
        await output.WriteLineAsync(batch.Status == BatchStatus.Published
            ? $"Published as revision {batch.PublishedRevision}: {batch.Result}"
            : $"Not published. {batch.Failure}");
        return batch.Status == BatchStatus.Published ? 0 : 1;
    }
}
