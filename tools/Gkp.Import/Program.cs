using System.Diagnostics;
using Gkp.Import;

try
{
    var arguments = Arguments.Parse(args);
    var connectionString = Environment.GetEnvironmentVariable("GKP_IMPORT_CONNECTION")
        ?? throw new UsageException("GKP_IMPORT_CONNECTION is not set.");

    var watch = Stopwatch.StartNew();
    await Intake.CheckAsync(connectionString);

    Console.WriteLine($"Reading {arguments.Source} for {arguments.Region} ...");
    var retrievedAt = DateTimeOffset.UtcNow;
    using ISource source = arguments.Source switch
    {
        Arguments.Osm => await OsmExtract.DownloadAsync(arguments),
        Arguments.Wikidata => await WikidataItems.DownloadAsync(arguments),
        _ => OvertureRelease.Download(arguments.Release ?? await OvertureRelease.FindLatestAsync(), arguments.Bounds),
    };
    Console.WriteLine($"Read {source.Release} after {watch.Elapsed.TotalSeconds:F1} s. Delivering ...");

    var delivery = new Delivery(source.Key, source.Release, arguments.Region, arguments.Bounds, retrievedAt);
    var (batch, records) = await Intake.DeliverAsync(connectionString, delivery, source.Read());
    Console.WriteLine($"Delivery {batch} is complete: {records} records, {watch.Elapsed.TotalSeconds:F1} s.");
    foreach (var line in source.Report())
    {
        Console.WriteLine($"  {line}");
    }

    return 0;
}
catch (UsageException exception)
{
    Console.Error.WriteLine($"{exception.Message}\n\n{Arguments.Usage}");
    return 2;
}
catch (Exception exception)
{
    Console.Error.WriteLine($"Nothing was delivered. {exception.Message}");
    return 1;
}
