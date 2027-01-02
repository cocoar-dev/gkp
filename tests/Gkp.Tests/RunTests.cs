using System.Net;
using System.Net.Http.Json;
using Gkp.Platform.Api;
using Gkp.Platform.Importing;

namespace Gkp.Tests;

/// <summary>What the service fetched, what comes next, and when.</summary>
public sealed class RunTests(Platform platform) : ScheduledImportTests(platform)
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Vienna");

    public override async ValueTask DisposeAsync()
    {
        await Execute("delete from intake.schedule");
        await base.DisposeAsync();
    }

    [Fact]
    public async Task Each_run_says_what_became_of_it()
    {
        var region = await Offer();
        await Choose(region, true);
        await Asked(region, "overture");
        var run = Assert.Single((await Plan()).Current);
        Assert.Equal((RunState.Running, "overture", region.Name, "Sample"), (run.State, run.Source, run.Region.Key, run.Region.Name));
        Assert.NotNull(run.StartedAt);

        await Answer(region, "overture", "2026-01-01.0", "2 left out", "1 without a name");
        await Asked(region, "osm");
        await Execute("update intake.job set finished_at = now(), failure = 'The source is away.' where finished_at is null");

        var runs = (await Runs($"region={region.Name}")).Items;
        Assert.Equal([("osm", RunState.Failed), ("overture", RunState.Published)], runs.Select(r => (r.Source, r.State)));
        Assert.Equal("The source is away.", runs[0].Failure);
        Assert.Equal(("2026-01-01.0", 2, 2), (runs[1].Release, runs[1].Records, runs[1].Result!.Created));
        Assert.Equal(["2 left out", "1 without a name"], runs[1].Report);
        Assert.True(runs[1].FinishedAt >= runs[1].StartedAt);
    }

    [Fact]
    public async Task Runs_can_be_narrowed_and_come_in_pages()
    {
        var region = await Offer();
        await Execute($"""
            insert into intake.job (region, source_key, created_at, started_at, finished_at, failure)
            select '{region.Name}', case when n = 2 then 'osm' else 'overture' end, now(), now(), now(), 'Away ' || n from generate_series(1, 3) n
            """);

        var first = await Runs($"region={region.Name}&limit=2");
        Assert.Equal(["Away 3", "Away 2"], first.Items.Select(r => r.Failure));
        var second = await Runs($"region={region.Name}&limit=2&before={first.Next}");
        Assert.Equal(("Away 1", null), (Assert.Single(second.Items).Failure, second.Next));
        Assert.Equal("Away 2", Assert.Single((await Runs($"region={region.Name}&source=osm&state=failed,review")).Items).Failure);
        Assert.Empty((await Runs($"region={region.Name}&state=published")).Items);
        await Fails(await Publisher.GetAsync("/api/v1/runs?state=lost"), HttpStatusCode.BadRequest, "invalid");
        await Fails(await Publisher.GetAsync("/api/v1/runs?limit=0"), HttpStatusCode.BadRequest, "invalid");
        Assert.Equal(HttpStatusCode.Forbidden, (await Editor.GetAsync("/api/v1/runs")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Editor.GetAsync("/api/v1/schedule")).StatusCode);
    }

    [Fact]
    public async Task A_delivery_that_nobody_decided_about_gets_out_of_date()
    {
        var region = await Offer();
        await Import(region, [.. Two(region), new("third-run", Claims(region, "Third", 900))], "2026-03-01.0");
        foreach (var source in (string[])["osm", "wikidata"])
        {
            await Change(source, new(30, true, "21:00", "04:00", "UTC"));
        }

        await Choose(region, true);
        await Start("overture", region.Name);
        await Asked(region, "overture");
        await Answer(region, "overture", "2026-01-01.0");
        await Until(async () =>
        {
            await Schedule.Run(default);
            return (await Runs($"region={region.Name}&source=overture&state=review")).Items.Count == 1;
        });

        await Import(region, Two(region), "2026-04-01.0");

        Assert.Equal(RunState.Outdated, Assert.Single((await Runs($"region={region.Name}&source=overture")).Items).State);
    }

    [Fact]
    public async Task The_settings_count_until_somebody_sets_a_schedule()
    {
        var region = await Fetched();
        var before = Assert.Single((await Plan()).Sources, s => s.Source == "osm");
        Assert.Equal((14, false, "21:00", "04:00", "UTC", null), (before.Days, before.Paused, before.From, before.Until, before.Zone, before.ChangedBy));

        var set = Assert.Single((await Change("osm", new(3, false, "09:30", "11:00", "Europe/Vienna"))).Sources, s => s.Source == "osm");

        Assert.Equal((3, false, "09:30", "11:00", "Europe/Vienna", "Test Editor"), (set.Days, set.Paused, set.From, set.Until, set.Zone, set.ChangedBy));
        Assert.Equal(new TimeSpan(9, 30, 0), TimeZoneInfo.ConvertTime(set.NextAt!.Value, Zone).TimeOfDay);
        var source = (await Info(region)).Sources.Single(s => s.Source == "osm");
        Assert.Equal(3, Math.Round((source.DueAt - source.RetrievedAt)!.Value.TotalDays));
        // Half an hour before and after it opens.
        Clock.Ahead = set.NextAt.Value.AddMinutes(-30) - DateTimeOffset.UtcNow;
        await Schedule.Run(default);
        Assert.Equal(0, await OpenJobs());
        Clock.Ahead += TimeSpan.FromHours(1);
        await Asked(region, "osm");

        var activity = await Get<ActivityAnswer>("admin/activity?kind=schedule_on&limit=1", Platform.Host.User("admin"));
        Assert.Equal("osm 3d 09:30–11:00 Europe/Vienna", activity.Items[0].Note);
        // The same again is no change.
        await Change("osm", new(3, false, "09:30", "11:00", "Europe/Vienna"));
        Assert.Equal(1, await Platform.Scalar<long>("select count(*) from intake.schedule"));
    }

    [Fact]
    public async Task A_paused_source_is_not_fetched_even_for_a_new_region()
    {
        await Change("overture", new(30, true, "21:00", "04:00", "UTC"));
        var region = await Offer();
        await Choose(region, true);

        await Asked(region, "osm");
        Assert.DoesNotContain((await Plan()).Upcoming, u => u.Source == "overture");
        await Fails(await Publisher.PostAsJsonAsync("/api/v1/runs", new StartRun("overture", region.Name)), HttpStatusCode.Conflict, "conflict");
        await Answer(region, "osm", "2026-01-02");

        await Change("overture", new(30, false, "21:00", "04:00", "UTC"));
        await Asked(region, "overture");
    }

    [Fact]
    public async Task A_pause_takes_back_what_has_not_begun()
    {
        var region = await Offer();
        await Choose(region, true);
        await Until(async () =>
        {
            await Schedule.Run(default);
            return await OpenJobs() == 1;
        });
        Assert.Equal(RunState.Waiting, Assert.Single((await Plan()).Current).State);

        await Change("overture", new(30, true, "21:00", "04:00", "UTC"));

        Assert.Equal(0, await Platform.Scalar<long>("select count(*) from intake.job where finished_at is null and source_key = 'overture'"));
    }

    [Fact]
    public async Task Somebody_can_start_one_source_for_all_regions_or_for_one()
    {
        var (one, other) = (await Fetched(), await Fetched());
        Assert.Equal(0, await OpenJobs());

        await Start("osm", one.Name);
        await Asked(one, "osm");
        await Answer(one, "osm", "2026-01-05");
        await Until(one, RegionState.Current);
        Assert.Equal(0, await OpenJobs());

        var plan = await Start("osm", null);
        Assert.Equal(
            [one.Name, other.Name], plan.Upcoming.Where(u => u.At <= DateTimeOffset.UtcNow).Concat(plan.Current.Select(r => new UpcomingRun(r.Source, r.Region, default)))
                .Where(u => u.Source == "osm").Select(u => u.Region.Key).Distinct().Order(StringComparer.Ordinal));

        // A region that is chosen later was not meant.
        await Execute("delete from intake.job where finished_at is null");
        await Choose(other, false);
        await Choose(other, true);
        Assert.DoesNotContain((await Plan()).Upcoming, u => u.Region.Key == other.Name && u.At <= DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task What_makes_no_sense_is_refused()
    {
        foreach (var wrong in new ChangeSchedule[]
        {
            new(0, false, "21:00", "04:00", "UTC"), new(5000, false, "21:00", "04:00", "UTC"), new(1, false, "25:00", "04:00", "UTC"),
            new(1, false, "21:00", "4", "UTC"), new(1, false, "21:00", "04:00", "Nowhere/Town"), new(1, false, null!, "04:00", "UTC"), new(1, false, "21:00", "04:00", null!),
        })
        {
            await Fails(await Publisher.PutAsJsonAsync("/api/v1/schedule/osm", wrong), HttpStatusCode.BadRequest, "invalid");
        }

        await Fails(await Publisher.PutAsJsonAsync("/api/v1/schedule/editorial", new ChangeSchedule(1, false, "21:00", "04:00", "UTC")), HttpStatusCode.NotFound, "not_found");
        await Fails(await Publisher.PostAsJsonAsync("/api/v1/runs", new StartRun("editorial", null)), HttpStatusCode.NotFound, "not_found");
        await Fails(await Publisher.PostAsJsonAsync("/api/v1/runs", new StartRun("osm", "nowhere")), HttpStatusCode.Conflict, "conflict");
    }

    [Theory]
    [InlineData("21:00", "04:00", "2026-01-01T23:30Z", "2026-01-01T23:30Z")]
    [InlineData("21:00", "04:00", "2026-01-01T03:59Z", "2026-01-01T03:59Z")]
    [InlineData("21:00", "04:00", "2026-01-01T04:00Z", "2026-01-01T21:00Z")]
    [InlineData("01:00", "05:00", "2026-01-01T06:00Z", "2026-01-02T01:00Z")]
    [InlineData("00:00", "00:00", "2026-01-01T12:00Z", "2026-01-01T12:00Z")]
    // By the clock of a zone: an hour earlier in summer, and at three in the night in which two o'clock does not exist.
    [InlineData("22:00", "05:00", "2026-01-01T12:00Z", "2026-01-01T21:00Z", "Europe/Vienna")]
    [InlineData("22:00", "05:00", "2026-07-01T12:00Z", "2026-07-01T20:00Z", "Europe/Vienna")]
    [InlineData("02:30", "05:00", "2026-03-28T12:00Z", "2026-03-29T01:30Z", "Europe/Vienna")]
    public void An_import_begins_in_the_hours_of_its_source(string from, string until, string now, string begins, string zone = "UTC")
    {
        var schedule = new SourceSchedule(1, false, TimeOnly.Parse(from), TimeOnly.Parse(until), TimeZoneInfo.FindSystemTimeZoneById(zone));

        Assert.Equal(DateTimeOffset.Parse(begins), schedule.NextOpening(DateTimeOffset.Parse(now)));
    }

    /// <summary>A region with all its sources, of which nothing is due.</summary>
    private async Task<Region> Fetched()
    {
        var region = await Offer();
        await Choose(region, true);
        foreach (var (source, release) in ((string, string)[])[("overture", "2026-01-01.0"), ("osm", "2026-01-02"), ("wikidata", "2026-01-03")])
        {
            await Asked(region, source);
            await Answer(region, source, release);
        }

        await Until(region, RegionState.Current);
        return region;
    }

    private Task<ScheduleAnswer> Plan() => Get<ScheduleAnswer>("schedule", Publisher);

    private Task<RunsAnswer> Runs(string question) => Get<RunsAnswer>($"runs?{question}", Publisher);

    private Task<long> OpenJobs() => Platform.Scalar<long>("select count(*) from intake.job where finished_at is null");

    private async Task<ScheduleAnswer> Change(string source, ChangeSchedule schedule)
    {
        var response = await Publisher.PutAsJsonAsync($"/api/v1/schedule/{source}", schedule);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await Read<ScheduleAnswer>(response);
    }

    private async Task<ScheduleAnswer> Start(string source, string? region)
    {
        var response = await Publisher.PostAsJsonAsync("/api/v1/runs", new StartRun(source, region));
        Assert.True(response.StatusCode == HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync());
        return await Read<ScheduleAnswer>(response);
    }
}
