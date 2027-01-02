using System.Diagnostics;

namespace Gkp.Import.Tests;

public sealed class WorkerTests(Database database) : IClassFixture<Database>
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task It_delivers_what_the_service_asks_for_and_says_what_failed()
    {
        var asked = new List<Job>();
        using var stop = new CancellationTokenSource();
        // What an earlier worker left behind when it was cut off.
        await Database.ExecuteAsync(
            database.Owner, "insert into intake.job (region, source_key, created_at, started_at) values ('sample', 'overture', now(), now() - interval '1 day')");

        var working = Worker(async (job, _) =>
        {
            asked.Add(job);
            if (job.Source == "osm")
            {
                return "The source is away.";
            }

            var delivery = new Delivery(job.Source, "2026-01-31.0", job.Region, new Area(Files.Area), DateTimeOffset.UtcNow, job.Id);
            await Intake.DeliverAsync(database.Importer, delivery, [new("a", new Claims { Name = "A", Position = new(50.5, 10.5), SourceDatasets = [] }, 0.5)], () => ["3 left out"]);
            return null;
        }).RunAsync(stop.Token);

        await UntilAsync("select exists (select from intake.job j join intake.batch b on b.id = j.delivery where j.finished_at is not null and j.failure is null and b.report = '{3 left out}')");
        await Database.ExecuteAsync(database.Owner, "insert into intake.job (region, source_key, created_at) values ('sample', 'osm', now())");
        await UntilAsync("select exists (select from intake.job where source_key = 'osm' and finished_at >= started_at and failure = 'The source is away.')");
        Assert.True(await database.ReadAsync<bool>("select seen_at > now() - interval '1 minute' and version <> '' from intake.tool"));
        Assert.True(await database.ReadAsync<bool>("select not exists (select from intake.region)"));

        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => working);
        Assert.Equal(["overture", "osm"], asked.Select(job => job.Source));
    }

    [Fact]
    public async Task A_delivery_nobody_asks_for_any_more_is_dropped()
    {
        var delivery = new Delivery("overture", "2026-01-31.0", "dropped", new Area(Files.Area), DateTimeOffset.UtcNow, 999);
        var record = new SourceRecord("a", new Claims { Name = "A", Position = new(50.5, 10.5), SourceDatasets = [] }, 0.5);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Intake.DeliverAsync(database.Importer, delivery, [record]));

        Assert.Equal(0, await database.ReadAsync<long>("select count(*) from intake.batch where region = 'dropped'"));
    }

    [Fact]
    public async Task An_import_that_is_ended_from_outside_says_so_and_leaves_nothing_behind()
    {
        var room = Path.Combine(Path.GetTempPath(), $"gkp-test-{Guid.NewGuid():N}");
        // As much as it takes to see that it worked in its folder.
        var start = new ProcessStartInfo("/bin/sh", ["-c", "echo download > \"$TMPDIR/file\" && test -f file && kill -9 $$"]);

        var failure = await Gkp.Import.Worker.RunAsync(start, room, TestContext.Current.CancellationToken);

        Assert.Contains("memory", failure);
        Assert.False(Directory.Exists(room));
    }

    // A list that cannot be read stops nothing.
    private Worker Worker(Func<Job, CancellationToken, Task<string?>> deliver) =>
        new(database.Importer, deliver, _ => throw new HttpRequestException("The list is away.")) { Pause = TimeSpan.FromMilliseconds(50) };

    private async Task UntilAsync(string condition)
    {
        var end = DateTime.UtcNow + Patience;
        while (!await database.ReadAsync<bool>(condition))
        {
            Assert.True(DateTime.UtcNow < end, condition);
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }
}
