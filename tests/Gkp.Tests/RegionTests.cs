using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gkp.Platform.Administration;
using Gkp.Platform.Api;
using Gkp.Platform.Hosting;
using Gkp.Platform.Importing;
using Npgsql;

namespace Gkp.Tests;

/// <summary>Regions that keep themselves up to date.</summary>
public sealed class RegionTests(Platform platform) : ScheduledImportTests(platform)
{
    [Fact]
    public async Task A_region_that_is_switched_on_gets_its_sources_one_after_the_other()
    {
        var region = await Offer();
        Assert.Equal(RegionState.Available, (await Info(region)).State);

        var chosen = await Choose(region, true);
        Assert.Equal((true, "Test Editor", RegionState.Waiting), (chosen.On, chosen.ChosenBy, chosen.State));
        Assert.Equal(["overture Waiting", "osm Waiting", "wikidata Waiting"], States(chosen));

        await Asked(region, "overture");
        Assert.Equal(["overture Running", "osm Waiting", "wikidata Waiting"], States(await Info(region)));
        // Nothing else is asked for as long as it runs.
        await Schedule.Run(default);
        Assert.Equal(1, await Platform.Scalar<long>("select count(*) from intake.job where finished_at is null"));
        await Answer(region, "overture", "2026-01-01.0");
        await Asked(region, "osm");
        await Answer(region, "osm", "2026-01-02");
        await Asked(region, "wikidata");
        await Answer(region, "wikidata", "2026-01-03");
        var done = await Until(region, RegionState.Current);

        Assert.Equal(["overture Current", "osm Current", "wikidata Current"], States(done));
        Assert.Equal([30, 14, 90], done.Sources.Select(s => (int)Math.Round((s.DueAt - s.RetrievedAt)!.Value.TotalDays)));
        Assert.Equal(2, done.Sources[0].Records);
        Assert.Equal("import schedule", await Platform.Scalar<string>($"select decided_by from catalog.batch where region = '{region.Name}' and source_key = 'osm'"));
    }

    [Fact]
    public async Task What_is_there_is_fetched_again_at_night_when_it_is_old()
    {
        var region = await Offer();
        await Import(region, Two(region));
        await Choose(region, true);
        await Asked(region, "osm");
        await Answer(region, "osm", "2026-01-02");
        await Asked(region, "wikidata");
        await Answer(region, "wikidata", "2026-01-03");
        await Until(region, RegionState.Current);

        // At noon, and then in the night after it.
        var today = DateTimeOffset.UtcNow.Date;
        Clock.Ahead = today.AddDays(15).AddHours(12) - DateTimeOffset.UtcNow.UtcDateTime;
        await Schedule.Run(default);
        Assert.Equal(0, await Platform.Scalar<long>("select count(*) from intake.job where finished_at is null"));
        Assert.Equal(["overture Current", "osm Waiting", "wikidata Current"], States(await Info(region)));
        Clock.Ahead += TimeSpan.FromHours(10);
        await Asked(region, "osm");
    }

    [Fact]
    public async Task Somebody_can_have_it_fetched_at_once()
    {
        var region = await Offer();
        await Import(region, Two(region));
        await Fails(await Publisher.PostAsync($"/api/v1/regions/{region.Name}/refresh", null), HttpStatusCode.Conflict, "conflict");
        await Choose(region, true);
        await Asked(region, "osm");
        await Answer(region, "osm", "2026-01-02");
        await Asked(region, "wikidata");
        await Answer(region, "wikidata", "2026-01-03");
        await Until(region, RegionState.Current);

        Assert.Equal(HttpStatusCode.OK, (await Publisher.PostAsync($"/api/v1/regions/{region.Name}/refresh", null)).StatusCode);

        await Asked(region, "overture");
    }

    [Fact]
    public async Task A_delivery_with_a_blocking_finding_waits_for_a_person_and_holds_nothing_else_up()
    {
        var region = await Offer();
        await Import(region, [.. Two(region), new("third", Claims(region, "Third", 900))], "2026-03-01.0");
        await Choose(region, true);
        await Asked(region, "osm");
        await Answer(region, "osm", "2026-01-02");
        await Asked(region, "wikidata");
        await Answer(region, "wikidata", "2026-01-03");
        await Until(region, RegionState.Current);
        await Publisher.PostAsync($"/api/v1/regions/{region.Name}/refresh", null);
        await Asked(region, "overture");

        // The clock of the database is behind the one of the service.
        await Execute("update intake.job set started_at = now() - interval '1 minute' where finished_at is null");
        // One of three records is missing, and the release is older.
        await Answer(region, "overture", "2026-01-01.0");
        await Asked(region, "osm");

        var info = await Info(region);
        Assert.Equal((RegionState.Attention, SourceState.Review), (info.State, info.Sources[0].State));
        Assert.Contains("import_waiting", await Concerns());
        var batch = await Get<BatchInfo>($"batches/{info.Sources[0].Batch}", Publisher);
        Assert.Equal((BatchStatus.Blocked, "import schedule"), (batch.Status, batch.SealedBy));

        // After a no it does not ask for the same again.
        await Publisher.PostAsJsonAsync($"/api/v1/batches/{batch.Id}/reject", new { });
        info = await Info(region);
        Assert.Equal(SourceState.Current, info.Sources[0].State);
        Assert.True(info.Sources[0].DueAt > DateTimeOffset.UtcNow.AddDays(29));
    }

    [Fact]
    public async Task A_failure_is_shown_and_tried_again_later()
    {
        var region = await Offer();
        await Choose(region, true);
        await Asked(region, "overture");

        await Execute("update intake.job set finished_at = now(), failure = 'The source is away.' where finished_at is null");

        // Wikidata needs OpenStreetMap, which does not need Overture.
        await Asked(region, "osm");
        var info = await Info(region);
        Assert.Equal((RegionState.Attention, SourceState.Failed, "The source is away."), (info.State, info.Sources[0].State, info.Sources[0].Failure));
        Assert.Contains("import_failed", await Concerns());
        await Execute("update intake.job set finished_at = now(), failure = 'The source is away.' where finished_at is null");
        await Schedule.Run(default);
        Assert.Equal(0, await Platform.Scalar<long>("select count(*) from intake.job where finished_at is null"));
        Clock.Ahead = TimeSpan.FromHours(7);
        await Asked(region, "overture");
    }

    [Fact]
    public async Task A_region_that_is_switched_off_keeps_its_places()
    {
        var region = await Offer();
        await Import(region, Two(region));
        await Choose(region, true);
        await Until(async () => await Platform.Scalar<long>("select count(*) from intake.job where finished_at is null") == 1);

        var info = await Choose(region, false);

        Assert.Equal((false, RegionState.Imported), (info.On, info.State));
        Assert.Null(info.Sources[0].DueAt);
        Assert.Equal(0, await Platform.Scalar<long>("select count(*) from intake.job where finished_at is null"));
        Assert.NotNull(await PlaceOf($"{region.Name}-0"));
        var activity = await Get<ActivityAnswer>("admin/activity?kind=region_on,region_off&limit=2", Platform.Host.User("admin"));
        Assert.Equal([("region_off", region.Name), ("region_on", region.Name)], activity.Items.Select(i => (i.Kind, i.Note)));
    }

    [Fact]
    public async Task What_was_imported_once_is_on_the_map_too()
    {
        var (offered, once) = (await Offer(), NewRegion());
        await Import(once, Two(once));

        var map = await Get<JsonElement>("regions/map", Publisher);
        var keys = map.GetProperty("features").EnumerateArray().Select(f => f.GetProperty("properties").GetProperty("key").GetString()).ToList();
        Assert.Contains(offered.Name, keys);
        Assert.Contains(once.Name, keys);
        var info = await Info(once);
        Assert.Equal((RegionState.Imported, false, null), (info.State, info.Offered, info.Name));
        await Fails(await Publisher.PutAsJsonAsync($"/api/v1/regions/{once.Name}", new { on = true }), HttpStatusCode.Conflict, "conflict");
        await Fails(await Publisher.PutAsJsonAsync("/api/v1/regions/nowhere", new { on = true }), HttpStatusCode.NotFound, "not_found");
        Assert.Equal(HttpStatusCode.Forbidden, (await Editor.GetAsync("/api/v1/regions")).StatusCode);
    }

    [Fact]
    public async Task Says_when_no_tool_is_there()
    {
        var region = await Offer();
        await Execute("delete from intake.tool");
        Assert.Null((await Get<RegionsAnswer>("regions", Publisher)).Tool);
        Assert.DoesNotContain("import_tool_missing", await Concerns());
        await Choose(region, true);
        Assert.Contains("import_tool_missing", await Concerns());
        await Execute("insert into intake.tool (version, seen_at) values ('1.2.3', now())");
        Assert.DoesNotContain("import_tool_missing", await Concerns());
        Assert.True((await Get<RegionsAnswer>("regions", Publisher)).Tool is { Version: "1.2.3", Present: true });
        Clock.Ahead = TimeSpan.FromMinutes(5);
        Assert.Contains("import_tool_missing", await Concerns());
    }
}
