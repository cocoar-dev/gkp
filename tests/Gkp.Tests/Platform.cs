using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Cocoar.Configuration.Providers;
using Cocoar.Configuration.Testing;
using Gkp.Engine;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Gkp.Platform.Hosting;
using Gkp.Platform.Identity;
using Gkp.Tests;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.Client;
using Npgsql;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Display;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(DatabaseServer))]

namespace Gkp.Tests;

/// <summary>One PostGIS for all tests. Each test class gets a database of its own.</summary>
public sealed class DatabaseServer : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("imresamu/postgis:18-3.6.1-alpine3.23").Build();

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    public string Name(string database) =>
        new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = database, MaxPoolSize = 20 }.ConnectionString;

    public async Task Create(string database)
    {
        await using var source = NpgsqlDataSource.Create(_container.GetConnectionString());
        await using var command = source.CreateCommand($"create database {database}");
        await command.ExecuteNonQueryAsync();
    }

    public static string NewName() => $"test_{Guid.NewGuid():N}";
}

public sealed class TestClock : TimeProvider
{
    public TimeSpan Ahead { get; set; }

    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Ahead;
}

public sealed class LogLines : ILogEventSink
{
    private static readonly MessageTemplateTextFormatter Format = new("{Level} {Message:lj} {Properties} {Exception}");
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _lines = new();

    public string All => string.Join('\n', _lines);

    public void Emit(LogEvent logEvent)
    {
        using var line = new StringWriter();
        Format.Format(logEvent, line);
        _lines.Enqueue(line.ToString());
    }
}

/// <summary>The service with real token validation. Only the keys of the identity provider are ours.</summary>
public class PlatformHost(string connection, string environment = "Production") : WebApplicationFactory<Program>
{
    public const string Issuer = "https://id.example";
    public const string Audience = "gkp";
    private static readonly RsaSecurityKey Key = new(RSA.Create(2048)) { KeyId = "test" };

    public TestClock Clock { get; } = new();

    public LogLines Log { get; } = new();

    public AuthSettings Auth { get; init; } = new() { Authority = Issuer, Audience = Audience, PeopleAddress = $"{Issuer}/people" };

    public LoadSettings Load { get; init; } = new();

    public ImportSettings Imports { get; init; } = new();

    public Action<IServiceCollection> Configure { get; init; } = _ => { };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ILogEventSink>().AddSingleton<ILogEventSink>(Log);
            services.AddSingleton<TimeProvider>(Clock);
            services.ConfigureAll<JwtBearerOptions>(o => o.Configuration = new OpenIdConnectConfiguration { Issuer = Issuer, SigningKeys = { Key } });
            Configure(services);
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        using var settings = CocoarTestConfiguration.AppendConfiguration(rule =>
        [
            rule.For<ConnectionStrings>().FromStatic(_ => new ConnectionStrings { Catalog = connection }),
            rule.For<AuthSettings>().FromStatic(_ => Auth),
            rule.For<LoadSettings>().FromStatic(_ => Load),
            rule.For<ImportSettings>().FromStatic(_ => Imports),
        ]);
        return base.CreateHost(builder);
    }

    public HttpClient User(params string[] permissions) => WithToken(Token(permissions));

    public HttpClient WithToken(string token)
    {
        var client = CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    /// <summary>What an agent connects with.</summary>
    /// <param name="version">Of the protocol. The newest one if missing.</param>
    public async Task<McpClient> Agent(HttpClient client, string? version = null) => await McpClient.CreateAsync(
        new HttpClientTransport(new() { Endpoint = new("https://localhost/mcp"), TransportMode = HttpTransportMode.StreamableHttp }, client),
        new() { ProtocolVersion = version });

    public static string Token(
        string[] permissions, string issuer = Issuer, string audience = Audience, TimeSpan? lifetime = null, SigningCredentials? credentials = null,
        string access = "{}", string user = "u1", string? name = "Test Editor", string? client = null, string? connection = null)
    {
        var expires = DateTime.UtcNow + (lifetime ?? TimeSpan.FromMinutes(5));
        var claims = new Dictionary<string, object>
        {
            ["sub"] = user,
            ["permission"] = permissions.Select(p => $"gkp:{p}").ToArray(),
            ["resource_access"] = JsonDocument.Parse(access).RootElement,
        };
        if (name is not null)
        {
            claims["name"] = name;
        }

        if (client is not null)
        {
            claims["azp"] = client;
        }

        if (connection is not null)
        {
            claims["oi_au_id"] = connection;
        }

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            NotBefore = expires.AddHours(-1),
            IssuedAt = expires.AddHours(-1),
            Expires = expires,
            Claims = claims,
            SigningCredentials = credentials ?? new(Key, SecurityAlgorithms.RsaSha256),
        });
    }

    public async Task<HttpResponseMessage> WaitUntilReady()
    {
        using var client = CreateClient();
        for (var attempt = 0; ; attempt++)
        {
            var response = await client.GetAsync("/health/ready");
            if (response.IsSuccessStatusCode || attempt == 200)
            {
                return response;
            }

            await Task.Delay(100);
        }
    }
}

/// <summary>A running service with an empty catalog.</summary>
public sealed class Platform(DatabaseServer server) : IAsyncLifetime
{
    private NpgsqlDataSource _database = null!;

    public PlatformHost Host { get; private set; } = null!;

    public string ConnectionString { get; private set; } = null!;

    public HttpClient Editor { get; private set; } = null!;

    public HttpClient Reader { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        var name = DatabaseServer.NewName();
        await server.Create(name);
        ConnectionString = server.Name(name);
        _database = NpgsqlDataSource.Create(ConnectionString);
        Host = new(ConnectionString);
        Assert.Equal(HttpStatusCode.OK, (await Host.WaitUntilReady()).StatusCode);
        Editor = Host.User("edit");
        Reader = Host.User("read");
    }

    public async ValueTask DisposeAsync()
    {
        await Host.DisposeAsync();
        await _database.DisposeAsync();
    }

    public T Service<T>() where T : notnull => Host.Services.GetRequiredService<T>();

    public async Task<T> Scalar<T>(string sql)
    {
        await using var command = _database.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>What an import leaves behind: a published batch, its records and the places they describe.</summary>
    public Task Import(string source, string region, double[] bounds, params (string Id, Guid Place, object Claims)[] records) =>
        Service<CatalogWriter>().Write(new("test", "import"), async change =>
        {
            var batch = await change.Connection.Scalar<long>("""
                insert into catalog.batch (intake_id, source_key, release, region, area, retrieved_at, sealed_by, record_count, status, published_revision)
                values (nextval(pg_get_serial_sequence('intake.batch', 'id')), $1, 'r1', $2, st_makeenvelope($3, $4, $5, $6, 4326), now(), 'test', $7, 'published', $8)
                returning id
                """, default, source, region, bounds[0], bounds[1], bounds[2], bounds[3], records.Length, change.Revision);
            foreach (var (id, place, claims) in records)
            {
                await change.Connection.Execute("""
                    insert into catalog.record (source_key, external_id, region, place_id, claims, confidence, content_hash, batch_id, link_kind, link_revision)
                    values ($1, $2, $3, $4, $5::jsonb, 0.8, '', $6, 'created', $7)
                    on conflict (source_key, external_id) where superseded_revision is null do update set claims = excluded.claims, batch_id = excluded.batch_id
                    """, default, source, id, region, place, JsonSerializer.Serialize(claims), batch, change.Revision);
                change.Affect(place);
            }

            return true;
        }, default);

    /// <summary>Whatever way a place took to its facts, deriving them again must give the same row.</summary>
    public async Task FactsAreDerived()
    {
        const string State = "select coalesce(md5(string_agg(p::text, '|' order by id)), '') from catalog.place p";
        var stored = await Scalar<string>(State);
        var ids = await Scalar<Guid[]>("select coalesce(array_agg(id), '{}') from catalog.place");
        await Assert.ThrowsAsync<RolledBack>(() => Service<CatalogWriter>().Write<bool>(new("test", "check"), async change =>
        {
            change.Affect(ids);
            Assert.Equal(0, await change.Resolve());
            Assert.Equal(stored, await change.Connection.Scalar<string>(State, default));
            throw new RolledBack();
        }, default));
    }

    private sealed class RolledBack : Exception;
}

/// <summary>Base of the tests of one database. Checks after each of them that no way of writing left other facts behind.</summary>
public abstract class PlatformTests(Platform platform) : IClassFixture<Platform>, IAsyncLifetime
{
    internal static readonly JsonSerializerOptions Json = Options();

    protected static readonly double[] Vienna = [16.1, 48.1, 16.6, 48.4];

    protected Platform Platform { get; } = platform;

    protected HttpClient Editor => Platform.Editor;

    protected HttpClient Reader => Platform.Reader;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public virtual async ValueTask DisposeAsync()
    {
        await Platform.FactsAreDerived();
        GC.SuppressFinalize(this);
    }

    private static JsonSerializerOptions Options()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));
        return options;
    }

    protected static object Entry(string attribute, object value) => new { attribute, value };

    protected static object At(double lat, double lon) => new { lat, lon };

    protected async Task<PlaceProfile> Create(string name, string category = "museum", double lat = 48.2, double lon = 16.37, params object[] more)
    {
        var response = await Editor.PostAsJsonAsync("/api/v1/places", new
        {
            entries = new[] { Entry("name", name), Entry("category", category), Entry("position", At(lat, lon)) }.Concat(more),
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Read<PlaceAnswer>(response)).Place!;
    }

    protected Task<PlaceAnswer> Get(Guid id, long? revision = null) => Get<PlaceAnswer>($"places/{id}{(revision is null ? "" : $"?revision={revision}")}");

    protected async Task<T> Get<T>(string path, HttpClient? client = null)
    {
        var response = await (client ?? Editor).GetAsync($"/api/v1/{path}");
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return await Read<T>(response);
    }

    protected Task<HttpResponseMessage> TryEdit(Guid id, long expectedRevision, object[]? entries = null, string[]? retract = null) =>
        Editor.PutAsJsonAsync($"/api/v1/places/{id}/entries", new { expectedRevision, entries, retract });

    protected async Task<PlaceProfile> Edit(PlaceProfile place, params object[] entries) => await Place(await TryEdit(place.Id, place.Revision, entries));

    protected async Task<PlaceProfile> Retract(PlaceProfile place, params string[] attributes) =>
        await Place(await TryEdit(place.Id, place.Revision, retract: attributes));

    protected Task<HttpResponseMessage> Try(Guid id, string action, object body) => Editor.PostAsJsonAsync($"/api/v1/places/{id}/{action}", body);

    protected async Task<PlaceProfile> Merge(PlaceProfile place, Guid into) =>
        await Place(await Try(place.Id, "merge", new { expectedRevision = place.Revision, into }));

    protected static async Task<PlaceProfile> Place(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await Read<PlaceAnswer>(response)).Place!;
    }

    protected static async Task<T> Read<T>(HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<T>(Json))!;

    protected static async Task Fails(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(status == response.StatusCode, $"{(int)response.StatusCode} {body}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(code, JsonDocument.Parse(body).RootElement.GetProperty("code").GetString());
    }
}
