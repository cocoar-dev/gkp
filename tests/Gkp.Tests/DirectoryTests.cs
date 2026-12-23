using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Web;
using Gkp.Platform.Administration;
using Gkp.Platform.Api;
using Gkp.Platform.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Gkp.Tests;

/// <summary>Who has access, as an identity provider with a management API says it.</summary>
public sealed class DirectoryTests(DatabaseServer server) : IAsyncLifetime
{
    private const string Assistant = "0b6f1c0e-5d0a-4d0e-9a57-2f2f0f6f4c11";
    private static readonly Guid Kim = new("5f0c8a52-7f5e-4c7b-8a39-0a3b2f1d9e77");

    private readonly Provider _provider = new();
    private PlatformHost _host = null!;
    private HttpClient _admin = null!;

    public async ValueTask InitializeAsync()
    {
        var name = DatabaseServer.NewName();
        await server.Create(name);
        _host = new(server.Name(name))
        {
            Auth = new()
            {
                Authority = PlatformHost.Issuer,
                Audience = PlatformHost.Audience,
                ClientId = "gkp-ui",
                ClientSecret = "not-a-secret",
                Directory = new() { App = "app-1", ClientId = "gkp-directory", ClientSecret = "neither-a-secret" },
            },
            Configure = services => services.AddHttpClient(AccessDirectory.Client).ConfigurePrimaryHttpMessageHandler(() => _provider),
        };
        await _host.WaitUntilReady();
        _admin = _host.User("admin");
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        _provider.Dispose();
    }

    [Fact]
    public async Task Says_who_has_access()
    {
        Assert.True((await _admin.GetFromJsonAsync<MeAnswer>("/api/v1/me", PlatformTests.Json))!.HasDirectory);
        var answer = (await _admin.GetFromJsonAsync<DirectoryAnswer>("/api/v1/admin/directory", PlatformTests.Json))!;
        Assert.Equal([new("Editors", true), new("Friends", false)], answer.Groups);
        Assert.Equal(
            [new(Kim.ToString(), "Kim Sample", CallerKind.Person), new("8a1f6f39-3a0e-4b8e-9d5c-6f1f0c2b7a10", "timetable", CallerKind.Service)], answer.Members);
        Assert.Equal(
            [(Assistant, Kim.ToString(), null), ("0b6f1c0e-5d0a-4d0e-9a57-2f2f0f6f4c12", "somebody", "notes")],
            answer.Connections.Select(c => (c.Id, c.Caller, c.Client)));
    }

    [Fact]
    public async Task Names_the_assistant_after_its_first_request()
    {
        async Task<Connection> Connection() => (await _admin.GetFromJsonAsync<DirectoryAnswer>("/api/v1/admin/directory", PlatformTests.Json))!.Connections.Single(c => c.Id == Assistant);
        async Task Ask(string? client)
        {
            using var assistant = _host.WithToken(PlatformHost.Token(["read"], user: Kim.ToString(), client: client, connection: Assistant));
            await assistant.GetAsync("/api/v1/me");
            await _host.Services.GetRequiredService<UsageRecording>().Write();
        }

        Assert.Null((await Connection()).LastAt);
        await Ask("https://assistant.example/client.json");
        var first = await Connection();
        Assert.Equal("https://assistant.example/client.json", first.Client);

        // A token without a client does not take the name away.
        await Ask(null);
        var second = await Connection();
        Assert.Equal(first.Client, second.Client);
        Assert.True(second.LastAt > first.LastAt);

        _host.Clock.Ahead = TimeSpan.FromDays(91);
        await _host.Services.GetRequiredService<UsageRecording>().Write();
        Assert.Equal((null, null), await Connection() is { } gone ? (gone.Client, gone.LastAt) : default);
    }

    [Fact]
    public async Task Ends_a_connection_at_once()
    {
        using var assistant = _host.WithToken(PlatformHost.Token(["read"], user: Kim.ToString(), connection: Assistant));
        using var other = _host.WithToken(PlatformHost.Token(["read"], user: Kim.ToString(), connection: "0b6f1c0e-5d0a-4d0e-9a57-2f2f0f6f4c12"));
        Assert.Equal(HttpStatusCode.OK, (await assistant.GetAsync("/api/v1/me")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync($"/api/v1/admin/connections/{Assistant}")).StatusCode);
        Assert.Equal([Assistant], _provider.Ended);
        Assert.Equal(HttpStatusCode.Unauthorized, (await assistant.GetAsync("/api/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await assistant.PostAsJsonAsync("/mcp", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync("/api/v1/me")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await _admin.DeleteAsync($"/api/v1/admin/connections/{Guid.NewGuid()}")).StatusCode);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Says_when_the_provider_does_not_answer(HttpStatusCode status)
    {
        _provider.Failure = status;
        foreach (var answer in new[] { await _admin.GetAsync("/api/v1/admin/directory"), await _admin.DeleteAsync($"/api/v1/admin/connections/{Assistant}") })
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, answer.StatusCode);
            Assert.DoesNotContain("id.example", await answer.Content.ReadAsStringAsync());
        }

        Assert.Contains($"status {(int)status}", _host.Log.All);
        Assert.DoesNotContain("neither-a-secret", _host.Log.All);
        Assert.Equal(HttpStatusCode.OK, (await _admin.GetAsync("/api/v1/admin/callers")).StatusCode);

        // The connection still stands there, so its tokens still count.
        using var assistant = _host.WithToken(PlatformHost.Token(["read"], connection: Assistant));
        Assert.Equal(HttpStatusCode.OK, (await assistant.GetAsync("/api/v1/me")).StatusCode);
    }

    [Fact]
    public async Task Does_without_what_makes_no_sense()
    {
        _provider.Scope = """{ "unexpected": true }""";
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await _admin.GetAsync("/api/v1/admin/directory")).StatusCode);
    }

    private sealed class Provider : HttpMessageHandler
    {
        public HttpStatusCode? Failure { get; set; }

        public List<string> Ended { get; } = [];

        public string Scope { get; set; } = $$"""
            {
              "AppId": "app-1",
              "RootGroups": [{ "Id": "x", "Name": "Friends", "HasPermissions": false }, { "Id": "y", "Name": "Editors", "HasPermissions": true }],
              "Principals": [
                { "Id": "OW8fig46jkudXG8fDCt6EA", "Type": "service-account", "DisplayName": "timetable", "IsActive": true, "AccountName": "timetable" },
                { "Id": "y", "Type": "group", "DisplayName": "Editors", "IsActive": true, "Name": "Editors" },
                { "Id": "{{Kim}}", "Type": "person", "DisplayName": "KS | Kim Sample", "IsActive": true, "AccountName": "kim", "Firstname": "Kim", "Lastname": "Sample" }
              ]
            }
            """;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("id.example", request.RequestUri!.Host);
            var path = request.RequestUri.PathAndQuery;
            if (path == "/connect/token")
            {
                var form = HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync(cancellationToken));
                Assert.Equal(
                    ("client_credentials", "gkp-directory", "neither-a-secret", "modgud.management", "urn:modgud:management-api"),
                    (form["grant_type"], form["client_id"], form["client_secret"], form["scope"], form["resource"]));
                return Answer("""{ "access_token": "management", "expires_in": 300 }""");
            }

            Assert.Equal("Bearer management", request.Headers.Authorization!.ToString());
            if (Failure is { } failure)
            {
                return new(failure);
            }

            if (request.Method == HttpMethod.Delete)
            {
                var id = path.Split('/')[^1];
                if (id != Assistant)
                {
                    return new(HttpStatusCode.NotFound);
                }

                Ended.Add(id);
                return new(HttpStatusCode.NoContent);
            }

            // The client of the user interface has one for each sign-in.
            return Answer(path switch
            {
                "/api/app/app-1/scope" => Scope,
                "/api/app/app-1/authorizations?limit=1000" => """
                    { "Items": [
                      { "Id": "0b6f1c0e-5d0a-4d0e-9a57-2f2f0f6f4c12", "Subject": "somebody", "ClientId": "notes", "Type": "permanent", "Scopes": [], "CreatedAt": "2026-09-18T09:12:44Z" },
                      { "Id": "0b6f1c0e-5d0a-4d0e-9a57-2f2f0f6f4c13", "Subject": "somebody", "ClientId": "gkp-ui", "Type": "ad-hoc", "Scopes": [], "CreatedAt": "2026-09-18T09:12:44Z" }
                    ], "NextAfter": "a+b" }
                    """,
                "/api/app/app-1/authorizations?limit=1000&after=a%2Bb" =>
                    $$"""{ "Items": [{ "Id": "{{Assistant}}", "Subject": "{{Kim}}", "Type": "permanent", "Scopes": ["openid"], "CreatedAt": "2026-09-19T09:12:44Z" }] }""",
                _ => throw new InvalidOperationException(path),
            });
        }

        private static HttpResponseMessage Answer(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
