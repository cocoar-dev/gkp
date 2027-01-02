using System.Diagnostics;
using System.Runtime.InteropServices;
using Gkp.Import;

try
{
    var arguments = args is ["serve"] ? null : await Arguments.ParseAsync(args, RegionIndex.FindAsync);
    var connectionString = Environment.GetEnvironmentVariable("GKP_IMPORT_CONNECTION")
        ?? throw new UsageException("GKP_IMPORT_CONNECTION is not set.");
    if (arguments is null)
    {
        await ServeAsync(connectionString);
        return 0;
    }

    var watch = Stopwatch.StartNew();
    await Intake.CheckAsync(connectionString);

    Console.WriteLine($"Reading {arguments.Source} for {arguments.Region} ...");
    var area = arguments.Bounds is { } bounds ? new Area(bounds) : await Area.DownloadAsync(arguments.Border!);
    var retrievedAt = DateTimeOffset.UtcNow;
    using ISource source = arguments.Source switch
    {
        Arguments.Osm => await OsmExtract.DownloadAsync(arguments, area),
        Arguments.Wikidata => await WikidataItems.DownloadAsync(arguments, area),
        _ => OvertureRelease.Download(arguments.Release ?? await OvertureRelease.FindLatestAsync(), area),
    };
    Console.WriteLine($"Read {source.Release} after {watch.Elapsed.TotalSeconds:F1} s. Delivering ...");

    var delivery = new Delivery(source.Key, source.Release, arguments.Region, area, retrievedAt, arguments.Job);
    var (batch, records) = await Intake.DeliverAsync(connectionString, delivery, source.Read(), source.Report);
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

// Until somebody stops the process.
static async Task ServeAsync(string connectionString)
{
    using var stop = new CancellationTokenSource();
    void Stop(PosixSignalContext signal)
    {
        signal.Cancel = true;
        stop.Cancel();
    }

    using var terminated = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
    using var interrupted = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
    try
    {
        await new Worker(connectionString, Worker.DeliverInProcessAsync, RegionIndex.DownloadAsync).RunAsync(stop.Token);
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested)
    {
    }
}
