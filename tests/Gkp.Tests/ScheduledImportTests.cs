using System.Net.Http.Json;
using System.Text.Json;
using Gkp.Platform.Api;
using Gkp.Platform.Importing;
using Npgsql;

namespace Gkp.Tests;

/// <summary>Base of the tests of what the service fetches by itself. The tests are the import tool.</summary>
public abstract class ScheduledImportTests(Platform platform) : DeliveryTests(platform)
{
    private protected ImportSchedule Schedule => Platform.Service<ImportSchedule>();

    protected TestClock Clock => Platform.Host.Clock;

    public override async ValueTask DisposeAsync()
    {
        // The next test finds nothing that is due, and the same time.
        await Execute("insert into intake.choice (region, action, actor) select key, 'off', 'test' from intake.region; delete from intake.job where finished_at is null");
        Clock.Ahead = TimeSpan.Zero;
        await base.DisposeAsync();
    }

    protected static Delivered[] Two(Region region) =>
        [new($"{region.Name}-0", Claims(region, "First sample")), new($"{region.Name}-1", Claims(region, "Second", 500))];

    protected static IEnumerable<string> States(RegionInfo region) => region.Sources.Select(s => $"{s.Source} {s.State}");

    protected async Task<Region> Offer()
    {
        var region = NewRegion();
        await Execute($"""
            insert into intake.region (key, name, countries, part, area)
            values ('{region.Name}', 'Sample', '{"{AT}"}', false, st_multi(st_makeenvelope({string.Join(',', region.Area.Select(d => d.ToString(System.Globalization.CultureInfo.InvariantCulture)))}, 4326)))
            """);
        return region;
    }

    protected async Task<RegionInfo> Info(Region region) => (await Get<RegionsAnswer>("regions", Publisher)).Regions.Single(r => r.Key == region.Name);

    protected async Task<RegionInfo> Choose(Region region, bool on)
    {
        var response = await Publisher.PutAsJsonAsync($"/api/v1/regions/{region.Name}", new { on });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await Read<RegionInfo>(response);
    }

    /// <summary>Waits until the service asks for it, and begins.</summary>
    protected async Task Asked(Region region, string source)
    {
        await Until(async () =>
        {
            await Schedule.Run(default);
            return await Platform.Scalar<long>(
                $"select count(*) from intake.job where finished_at is null and region = '{region.Name}' and source_key = '{source}'") == 1;
        });
        await Execute("update intake.job set started_at = now() where finished_at is null");
    }

    protected async Task Answer(Region region, string source, string release, params string[] report)
    {
        var records = source == "wikidata" ? [new($"Q{region.Name}", Claims(region, "First sample"))] : Two(region);
        var delivery = await Deliver(region, records, release, source);
        await Execute($"update intake.batch set report = '{{{string.Join(',', report)}}}' where id = {delivery}");
        await Execute($"update intake.job set finished_at = now(), delivery = {delivery} where finished_at is null");
    }

    protected async Task<RegionInfo> Until(Region region, RegionState state)
    {
        await Until(async () =>
        {
            await Schedule.Run(default);
            return (await Info(region)).State == state;
        });
        return await Info(region);
    }

    protected static async Task Until(Func<Task<bool>> condition)
    {
        for (var attempt = 0; !await condition(); attempt++)
        {
            Assert.True(attempt < 400, "It does not happen.");
            await Task.Delay(25);
        }
    }

    protected async Task<string[]> Concerns()
    {
        var state = await Get<JsonElement>("admin/state", Platform.Host.User("admin"));
        return [.. state.GetProperty("concerns").EnumerateArray().Select(c => c.GetString()!)];
    }

    protected async Task Execute(string sql)
    {
        await using var command = Database.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }
}
