using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Gkp.Platform.Administration;
using Gkp.Platform.Api;
using Gkp.Platform.Identity;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Gkp.Tests;

/// <summary>What the service says about itself.</summary>
public sealed class StateTests(DatabaseServer server) : IAsyncLifetime
{
    private readonly Provider _provider = new();
    private PlatformHost _host = null!;
    private HttpClient _admin = null!;
    private NpgsqlDataSource _database = null!;

    public async ValueTask InitializeAsync()
    {
        var name = DatabaseServer.NewName();
        await server.Create(name);
        _database = NpgsqlDataSource.Create(server.Name(name));
        _host = new(server.Name(name))
        {
            Configure = services => services.AddHttpClient(SignInProbe.Client).ConfigurePrimaryHttpMessageHandler(() => _provider),
        };
        await _host.WaitUntilReady();
        _admin = _host.User("admin");
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        await _database.DisposeAsync();
        _provider.Dispose();
    }

    private async Task<JsonElement> State()
    {
        var answer = await _admin.GetAsync("/api/v1/admin/state");
        var text = await answer.Content.ReadAsStringAsync();
        Assert.True(answer.IsSuccessStatusCode, text);
        Assert.DoesNotContain("id.example", text);
        return JsonDocument.Parse(text).RootElement;
    }

    private static string[] Concerns(JsonElement state) => [.. state.GetProperty("concerns").EnumerateArray().Select(c => c.GetString()!)];

    private async Task Execute(string sql)
    {
        await using var command = _database.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Says_how_an_empty_service_is()
    {
        var state = await State();
        Assert.Equal(["service", "database", "catalog", "backup", "signIn", "sources", "load", "concerns"], state.EnumerateObject().Select(p => p.Name));
        Assert.Matches(@"^\d+\.\d+\.\d+[^+]*$", state.GetProperty("service").GetProperty("version").GetString());
        Assert.InRange(state.GetProperty("service").GetProperty("startedAt").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow);
        var database = state.GetProperty("database");
        Assert.Matches(@"^\d+\.\d+$", database.GetProperty("version").GetString());
        Assert.Equal(Gkp.Platform.Hosting.Migration.All[^1].Name, database.GetProperty("migration").GetString());
        Assert.True(database.GetProperty("sizeBytes").GetInt64() > 1_000_000);
        Assert.Equal("""{"revision":0,"changedAt":null,"places":0,"openReviews":0,"openReports":0}""", state.GetProperty("catalog").GetRawText());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("backup").ValueKind);
        Assert.Equal("""{"kind":"oidc","answers":true}""", state.GetProperty("signIn").GetRawText());
        Assert.Equal("""{"parallel":16,"running":1,"refused":0}""", state.GetProperty("load").GetRawText());
        Assert.Equal(["backup_missing"], Concerns(state));
    }

    [Fact]
    public async Task Counts_the_places_and_what_is_open()
    {
        await State();
        await Execute("""
            insert into catalog.revision (actor, action) values ('test', 'import');
            insert into catalog.place (id, created_revision, revision, withdrawn, name, category, position, facts, search_keys, search_text)
            select gen_random_uuid(), 1, 1, nr = 3, 'Example', 'museum', st_point(16.37, 48.2, 4326), '{}', '{}', '' from generate_series(1, 3) nr;
            insert into inbox.report (place_id, place_revision, topic, reporter, reporter_name, reported_at, status)
            select id, 1, 'closed', 'u9', 'Kim Example', now(), case when withdrawn then 'done' else 'open' end from catalog.place;
            insert into catalog.batch (intake_id, source_key, release, region, area, retrieved_at, sealed_by, record_count, status, published_revision)
            select age, 'osm', 'r1', 'region-' || age, st_makeenvelope(1, 1, 2, 2, 4326), now() - make_interval(days => age), 'test', 0, 'published', 1
            from unnest(array[59, 61]) age
            """);
        var state = await State();
        var catalog = state.GetProperty("catalog");
        Assert.Equal((1, 2, 2), (catalog.GetProperty("revision").GetInt32(), catalog.GetProperty("places").GetInt32(), catalog.GetProperty("openReports").GetInt32()));
        Assert.Equal(JsonValueKind.String, catalog.GetProperty("changedAt").ValueKind);
        Assert.Equal([("OpenStreetMap", 59, false), ("OpenStreetMap", 61, true)], state.GetProperty("sources").EnumerateArray()
            .Select(s => (s.GetProperty("name").GetString()!, s.GetProperty("ageDays").GetInt32(), s.GetProperty("overdue").GetBoolean())));
        Assert.Equal(["backup_missing", "source_overdue"], Concerns(state));
    }

    [Fact]
    public async Task Knows_the_backup_from_what_its_runs_noted()
    {
        async Task<BackupInfo> After(string run, params string[] concerns)
        {
            await Execute($"insert into operation.backup (finished_at, succeeded, size_bytes, note) values ({run})");
            var state = await State();
            Assert.Equal(concerns, Concerns(state));
            return state.GetProperty("backup").Deserialize<BackupInfo>(JsonSerializerOptions.Web)!;
        }

        var never = await After("now() - interval '40 hours', false, null, 'No space'", "backup_failed");
        Assert.Equal((false, null, "No space", null), (never.Succeeded, never.SizeBytes, never.Note, never.LastSuccessAt));
        await After("now() - interval '27 hours', true, 1000, null", "backup_overdue");
        var failed = await After("now() - interval '3 hours', false, null, null", "backup_failed", "backup_overdue");
        Assert.True(failed.LastSuccessAt < failed.FinishedAt);
        var good = await After("now() - interval '25 hours', true, 1000, null", "backup_failed");
        Assert.Equal(failed.FinishedAt, good.FinishedAt);
        good = await After("now(), true, 2000, null");
        Assert.Equal((true, 2000, good.FinishedAt), (good.Succeeded, good.SizeBytes, good.LastSuccessAt));
    }

    [Fact]
    public async Task Says_nothing_about_backups_that_it_does_not_watch()
    {
        async Task<StateAnswer> Unwatched() => await _host.Services.GetRequiredService<StateReader>().Read(new() { MaxBackupAgeHours = 0 }, CancellationToken.None);
        Assert.Empty((await Unwatched()).Concerns);

        await Execute("insert into operation.backup (finished_at, succeeded) values (now() - interval '40 hours', false)");
        var state = await Unwatched();
        Assert.Empty(state.Concerns);
        Assert.Null(state.Backup);
    }

    [Fact]
    public async Task Answers_soon_when_the_provider_does_not()
    {
        _provider.Answer = async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            throw new UnreachableException();
        };
        var watch = Stopwatch.StartNew();
        var states = await Task.WhenAll(State(), State());
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), $"The answer took {watch.Elapsed}.");
        Assert.All(states, state => Assert.False(state.GetProperty("signIn").GetProperty("answers").GetBoolean()));
        Assert.Contains("sign_in_unavailable", Concerns(states[0]));
        Assert.Equal(1, _provider.Asked);

        // The provider is asked once a minute only.
        _provider.Answer = _ => throw new HttpRequestException("https://id.example is not reachable");
        Assert.Contains("sign_in_unavailable", Concerns(await State()));
        Assert.Equal(1, _provider.Asked);
        _host.Clock.Ahead += TimeSpan.FromMinutes(1);
        Assert.Contains("sign_in_unavailable", Concerns(await State()));
        Assert.Equal(2, _provider.Asked);

        _provider.Answer = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        _host.Clock.Ahead += TimeSpan.FromMinutes(1);
        Assert.DoesNotContain("sign_in_unavailable", Concerns(await State()));
        Assert.DoesNotContain("id.example", _host.Log.All);
    }

    private sealed class Provider : HttpMessageHandler
    {
        private int _asked;

        public int Asked => _asked;

        public Func<CancellationToken, Task<HttpResponseMessage>> Answer { get; set; } = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal($"{PlatformHost.Issuer}/.well-known/openid-configuration", request.RequestUri!.ToString());
            Interlocked.Increment(ref _asked);
            return Answer(cancellationToken);
        }
    }
}
