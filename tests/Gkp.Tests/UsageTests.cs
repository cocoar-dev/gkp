using System.Net;
using System.Text.Json;
using Gkp.Platform.Administration;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Gkp.Platform.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Gkp.Tests;

/// <summary>Who uses the service. How the session of a browser counts is in <see cref="SignInTests"/>.</summary>
public sealed class UsageTests(Platform platform, DatabaseServer server) : PlatformTests(platform)
{
    // Of today, because old days are deleted.
    private static readonly DateTimeOffset Noon = new(DateTime.UtcNow.Date.AddHours(12), TimeSpan.Zero);

    private static string NewUser() => Guid.NewGuid().ToString("N");

    private static UsageKey Key(string user, string way = UsageCounter.Api, string? client = null) => new(user, way, client, DateOnly.FromDateTime(Noon.UtcDateTime));

    private static Usage Use(string? name = null, int minutes = 0, params string[] permissions) =>
        new(name, permissions, Noon.AddMinutes(minutes), Noon.AddMinutes(minutes), 1);

    private HttpClient Client(string user, string? name = "Kim Example", string? client = null, params string[] permissions) =>
        Platform.Host.WithToken(PlatformHost.Token(permissions is [] ? ["read"] : permissions, user: user, name: name, client: client));

    private async Task<CallerInfo?> Caller(string user)
    {
        await Platform.Service<UsageRecording>().Write();
        using var admin = Platform.Host.User("admin");
        return (await Get<CallerInfo[]>("admin/callers", admin)).SingleOrDefault(c => c.Id == user);
    }

    private UsageRecording Recording(UsageCounter counter, NpgsqlDataSource database) =>
        new(database, Platform.Service<DatabaseState>(), counter, Platform.Host.Clock, NullLogger<UsageRecording>.Instance);

    [Fact]
    public async Task Counts_each_way_by_itself()
    {
        var user = NewUser();
        using var api = Client(user, client: "script", permissions: "suggest");
        using var other = Client(user, client: "assistant");
        await api.GetAsync("/api/v1/me");
        await api.GetAsync("/api/v1/places?q=secret");
        await using (var agent = await Platform.Host.Agent(other))
        {
            await agent.CallToolAsync("get_coverage");
        }

        var caller = (await Caller(user))!;
        Assert.Equal(("Kim Example", CallerKind.Person, "read suggest"), (caller.Name, caller.Kind, string.Join(' ', caller.Permissions)));
        Assert.Equal([("agent", "assistant"), ("api", "script")], caller.Uses.Select(u => (u.Way, u.Client)));
        Assert.Equal(2, caller.Uses[1].Requests);
        Assert.Equal(caller.Uses.Sum(u => u.Requests), Assert.Single(caller.Days).Requests);
        Assert.True(caller.FirstAt < caller.LastAt);

        await api.GetAsync("/api/v1/me");
        Assert.Equal(3, (await Caller(user))!.Uses.Single(u => u.Way == "api").Requests);
        Assert.Equal(0, await Platform.Scalar<long>(
            "select count(*) from access.caller c left join access.use u using (identifier) where concat(c::text, u::text) like any ('{%secret%,%/api/%,%127.0.0.1%}')"));
    }

    [Fact]
    public async Task Counts_only_who_was_let_in_and_asked_the_api()
    {
        var (stranger, reader) = (NewUser(), NewUser());
        using var refused = Client(stranger, permissions: "other");
        using var client = Client(reader);
        Assert.Equal(HttpStatusCode.Forbidden, (await refused.GetAsync("/api/v1/places?q=a")).StatusCode);
        // The user interface asks this after every sign-in, to say that the account has no permission.
        Assert.Equal(HttpStatusCode.OK, (await refused.GetAsync("/api/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/admin/state")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/data")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/nothing")).StatusCode);
        await client.GetAsync("/");
        Assert.Null(await Caller(stranger));
        Assert.Null(await Caller(reader));
    }

    [Fact]
    public async Task A_service_only_ever_uses_the_api_and_names_nobody()
    {
        var (service, assistant) = (NewUser(), NewUser());
        using var one = Client(service, name: null, client: "nightly");
        using var other = Client(assistant, name: null);
        await one.GetAsync("/api/v1/me");
        await using (await Platform.Host.Agent(other))
        {
        }

        Assert.Equal((null, CallerKind.Service), await Caller(service) is { } c ? (c.Name, c.Kind) : default);
        Assert.Equal((null, CallerKind.Person), await Caller(assistant) is { } a ? (a.Name, a.Kind) : default);

        // Also when the days that say so are deleted.
        await Platform.Scalar<object>($"with gone as (delete from access.use where identifier = '{assistant}' returning 1) select count(*) from gone");
        Assert.Equal((CallerKind.Person, 0, 0), await Caller(assistant) is { } later ? (later.Kind, later.Uses.Count, later.Days.Count) : default);
    }

    [Fact]
    public async Task Everybody_at_this_computer_uses_the_interface_in_development()
    {
        var name = DatabaseServer.NewName();
        await server.Create(name);
        await using var host = new PlatformHost(server.Name(name), "Development") { Auth = new() };
        await host.WaitUntilReady();
        async Task<JsonElement> Ask(string path)
        {
            var answer = await host.Server.SendAsync(http =>
            {
                http.Connection.RemoteIpAddress = IPAddress.Loopback;
                http.Request.Host = new("localhost");
                http.Request.Path = path;
            });
            return (await JsonDocument.ParseAsync(answer.Response.Body)).RootElement;
        }

        Assert.Equal(["read", "suggest", "edit", "publish", "admin"], (await Ask("/api/v1/me")).GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
        await host.Services.GetRequiredService<UsageRecording>().Write();
        var use = Assert.Single(Assert.Single((await Ask("/api/v1/admin/callers")).EnumerateArray()).GetProperty("uses").EnumerateArray());
        Assert.Equal(("web", JsonValueKind.Null), (use.GetProperty("way").GetString(), use.GetProperty("client").ValueKind));
        var signIn = (await Ask("/api/v1/admin/state")).GetProperty("signIn");
        Assert.Equal(("development", JsonValueKind.Null), (signIn.GetProperty("kind").GetString(), signIn.GetProperty("answers").ValueKind));
    }

    [Fact]
    public async Task Writes_what_is_left_at_the_end()
    {
        var name = DatabaseServer.NewName();
        await server.Create(name);
        await using (var host = new PlatformHost(server.Name(name)))
        {
            await host.WaitUntilReady();
            using var client = host.User("read");
            await client.GetAsync("/api/v1/me");
        }

        await using var database = NpgsqlDataSource.Create(server.Name(name));
        await using var command = database.CreateCommand("select sum(requests)::int from access.use");
        Assert.Equal(1, await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Does_not_wait_for_a_change_of_the_catalog()
    {
        var user = NewUser();
        using var client = Client(user);
        await Platform.Service<CatalogWriter>().Write(new("test", "import"), async change =>
        {
            await change.Connection.Execute("lock table catalog.place, catalog.revision in exclusive mode", default);
            await client.GetAsync("/api/v1/me");
            Assert.NotNull(await Caller(user).WaitAsync(TimeSpan.FromSeconds(20)));
            return true;
        }, default);
    }

    [Fact]
    public async Task Loses_nothing_while_the_database_is_away()
    {
        var user = NewUser();
        var counter = new UsageCounter();
        await using var missing = NpgsqlDataSource.Create("Host=127.0.0.1;Port=9;Username=nobody");
        counter.Count(Key(user), Use("Old Name", 0, "read"));
        for (var attempt = 0; attempt < 3; attempt++)
        {
            await Assert.ThrowsAnyAsync<NpgsqlException>(() => Recording(counter, missing).Write());
            counter.Count(Key(user), Use(attempt == 0 ? "New Name" : null, attempt + 1, "read", "edit"));
        }

        await Recording(counter, Platform.Service<NpgsqlDataSource>()).Write();
        Assert.Empty(counter.Take().Counted);
        Assert.Equal(4, await Platform.Scalar<long>($"select requests from access.use where identifier = '{user}'"));
        Assert.Equal("New Name read,edit 00:03:00", await Platform.Scalar<string>(
            $"select concat_ws(' ', name, array_to_string(permissions, ','), last_at - first_at) from access.caller where identifier = '{user}'"));
    }

    [Theory]
    [InlineData("web 0 edit, agent 1 read", "edit")]
    [InlineData("agent 0 read", "read")]
    [InlineData("agent 0 read, agent 1 suggest", "suggest")]
    [InlineData("agent 2 read, web 1 edit", "edit")]
    [InlineData("web 1 edit, agent 5 read, api 3 publish", "publish")]
    [InlineData("web 3 edit, web 1 publish", "edit")]
    public async Task An_agent_does_not_hide_what_the_person_may(string uses, string expected)
    {
        var user = NewUser();
        foreach (var use in uses.Split(", ").Select(u => u.Split(' ')))
        {
            var counter = new UsageCounter();
            counter.Count(Key(user, use[0]), Use("Kim", int.Parse(use[1]), use[2]));
            await Recording(counter, Platform.Service<NpgsqlDataSource>()).Write();
        }

        Assert.Equal(expected, await Platform.Scalar<string>($"select array_to_string(permissions, ' ') from access.caller where identifier = '{user}'"));
    }

    [Fact]
    public void Never_keeps_more_than_its_limit()
    {
        var counter = new UsageCounter();
        for (var round = 0; round < 3; round++)
        {
            for (var i = 0; i < UsageCounter.MaxKeys; i++)
            {
                counter.Count(Key($"{round}-{i}"), Use());
            }

            var (counted, missed) = counter.Take();
            Assert.Equal((UsageCounter.MaxKeys, round == 0 ? 0 : UsageCounter.MaxKeys + 1), (counted.Count, missed));
            // Those that are being written still take their room, because this may fail.
            counter.Count(Key("late"), Use());
            counter.Settle(counted, 0);
        }

        var all = counter.Take();
        Assert.All(all.Counted, c => Assert.StartsWith("0-", c.Key.Identifier));
        counter.Settle(all.Counted, all.Counted.Count);
        counter.Count(Key("late"), Use());
        Assert.Equal((1, 0), counter.Take() is var (after, none) ? (after.Count, none) : default);
    }

    [Fact]
    public async Task One_that_cannot_be_written_does_not_hold_up_the_others()
    {
        var user = NewUser();
        var counter = new UsageCounter();
        counter.Count(Key(NewUser()), Use("No\0name"));
        counter.Count(Key(user), Use());
        await Recording(counter, Platform.Service<NpgsqlDataSource>()).Write();
        Assert.Equal(1, await Platform.Scalar<long>($"select count(*) from access.use where identifier = '{user}'"));
        Assert.Empty(counter.Take().Counted);
    }

    [Fact]
    public async Task Keeps_the_days_for_a_while_and_shows_the_last_ones()
    {
        var user = NewUser();
        using var client = Client(user);
        await client.GetAsync("/api/v1/me");
        await Caller(user);
        await Platform.Scalar<object>($"""
            with old as (
              insert into access.use (identifier, way, client, day, requests, last_at)
              select '{user}', 'api', null, (now() at time zone 'utc')::date - age, 10, now() - make_interval(days => age) from unnest(array[29, 30, 90, 91]) age
              returning 1)
            select count(*) from old
            """);
        var caller = (await Caller(user))!;
        Assert.Equal([10, 1], caller.Days.Select(d => d.Requests));
        Assert.Equal(11, Assert.Single(caller.Uses).Requests);
        var kept = await Platform.Scalar<int[]>(
            $"select array_agg((now() at time zone 'utc')::date - day order by day desc) from access.use where identifier = '{user}'");
        Assert.Equal([0, 29, 30, 90], kept);
    }
}
