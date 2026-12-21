using System.Diagnostics;
using Gkp.Import;

try
{
    var arguments = Arguments.Parse(args);
    var connectionString = Environment.GetEnvironmentVariable("GKP_IMPORT_CONNECTION")
        ?? throw new UsageException("GKP_IMPORT_CONNECTION is not set.");

    var watch = Stopwatch.StartNew();
    await Intake.CheckAsync(connectionString);

    var release = arguments.Release == Arguments.Latest ? await OvertureRelease.FindLatestAsync() : arguments.Release;
    Console.WriteLine($"Reading Overture {release} for {arguments.Region} ...");
    var retrievedAt = DateTimeOffset.UtcNow;
    using var places = OvertureRelease.Download(release, arguments.Bounds);
    Console.WriteLine($"Read after {watch.Elapsed.TotalSeconds:F1} s. Delivering ...");

    var delivery = new Delivery("overture", release, arguments.Region, arguments.Bounds, retrievedAt);
    var (batch, records) = await Intake.DeliverAsync(connectionString, delivery, places.Read());
    Console.WriteLine($"Delivery {batch} is complete: {records} records, {places.Skipped} skipped without a usable name, {watch.Elapsed.TotalSeconds:F1} s.");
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
