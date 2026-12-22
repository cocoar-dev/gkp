using Gkp.Platform.Api;
using Gkp.Platform.Hosting;

namespace Gkp.Platform.Importing;

/// <summary>Seals and publishes a delivery from the command line.</summary>
internal static class PublishCommand
{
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

        return await CommandLine.Run((services, cancellationToken) => Publish(services, source, region, force, output, cancellationToken), output);
    }

    private static async Task<int> Publish(
        IServiceProvider services, string source, string region, bool force, TextWriter output, CancellationToken cancellationToken)
    {
        var publisher = services.GetRequiredService<BatchPublisher>();
        var batches = services.GetRequiredService<BatchReader>();
        var delivery = (await batches.Intake(cancellationToken)).FirstOrDefault(i => i.Complete && i.Source == source && i.Region == region);
        var id = delivery is not null
            ? await services.GetRequiredService<BatchSealer>().Seal(delivery.Id, CommandLine.Actor, cancellationToken)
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
            await publisher.Request(id, CommandLine.Actor, force, cancellationToken);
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
