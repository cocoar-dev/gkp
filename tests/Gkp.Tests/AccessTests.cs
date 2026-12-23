using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gkp.Platform.Api;
using Gkp.Platform.Hosting;
using Gkp.Platform.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace Gkp.Tests;

public sealed class AccessTests(Platform platform) : PlatformTests(platform)
{
    private static readonly string Id = Guid.NewGuid().ToString();

    private IEnumerable<(string Method, string Path, RouteEndpoint Endpoint)> Endpoints() =>
        from endpoint in Platform.Service<IEnumerable<EndpointDataSource>>().SelectMany(s => s.Endpoints).OfType<RouteEndpoint>()
        let path = "/" + endpoint.RoutePattern.RawText!.TrimStart('/').Replace("{id:guid}", Id).Replace("{id:long}", "999999999").Replace("{documentName}", "v1")
        where path.StartsWith("/api/", StringComparison.Ordinal) && !path.Contains("**")
        from method in endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods
        select (method, path, endpoint);

    private static HttpRequestMessage Request(string method, string path) =>
        new(new(method), path) { Content = method == "GET" ? null : new StringContent("{}", null, "application/json") };

    [Fact]
    public async Task Nothing_of_the_api_answers_without_a_sign_in()
    {
        using var nobody = Platform.Host.CreateClient();
        var endpoints = Endpoints().ToList();
        Assert.True(endpoints.Count >= 25);
        foreach (var (method, path, endpoint) in endpoints)
        {
            Assert.Null(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
            await Fails(await nobody.SendAsync(Request(method, path)), HttpStatusCode.Unauthorized, "unauthenticated");
        }
    }

    [Fact]
    public async Task Each_permission_opens_only_its_own_endpoints()
    {
        using var stranger = Platform.Host.User("something");
        using var suggester = Platform.Host.User("suggest");
        using var publisher = Platform.Host.User("publish");
        using var admin = Platform.Host.User("admin");
        foreach (var (method, path, endpoint) in Endpoints().Where(e => e.Path != "/api/v1/me"))
        {
            await Fails(await stranger.SendAsync(Request(method, path)), HttpStatusCode.Forbidden, "forbidden");
            var policy = Assert.Single(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()).Policy;
            foreach (var (client, own) in new (HttpClient, string[])[]
            {
                (Reader, [Permissions.Read]),
                (suggester, [Permissions.Read, Permissions.Suggest]),
                (Editor, [Permissions.Read, Permissions.Suggest, Permissions.Edit]),
                (publisher, [Permissions.Read, Permissions.Publish]),
                (admin, [Permissions.Read, Permissions.Admin]),
            })
            {
                var answer = await client.SendAsync(Request(method, path));
                Assert.True(
                    own.Contains(policy) == (answer.StatusCode != HttpStatusCode.Forbidden),
                    $"{own[^1]} at {method} {path}: {answer.StatusCode}");
            }
        }
    }

    [Theory]
    [InlineData("read", "read")]
    [InlineData("suggest", "read suggest")]
    [InlineData("edit", "read suggest edit")]
    [InlineData("publish", "read publish")]
    [InlineData("edit publish", "read suggest edit publish")]
    [InlineData("admin", "read admin")]
    [InlineData("edit publish admin", "read suggest edit publish admin")]
    [InlineData("other", "")]
    public async Task Says_who_somebody_is(string granted, string expected)
    {
        using var client = Platform.Host.User(granted.Split(' '));
        var me = await Get<MeAnswer>("me", client);
        Assert.Equal(("Test Editor", expected, "oidc"), (me.Name, string.Join(' ', me.Permissions), me.SignIn));
        Assert.Equal(me.Permissions.Contains("admin") ? $"{PlatformHost.Issuer}/people" : null, me.PeopleAddress);
    }

    [Theory]
    [InlineData("""{ "gkp": { "permissions": ["gkp:edit", "other:all"] }, "other": { "permissions": ["gkp:publish"] } }""", "read suggest edit")]
    [InlineData("""{ "other": { "permissions": ["gkp:edit"] } }""", "")]
    [InlineData("""{ "gkp": { "roles": ["gkp:edit"], "permissions": "gkp:edit" } }""", "")]
    [InlineData("""{ "gkp": ["gkp:edit"] }""", "")]
    [InlineData("\"gkp:edit\"", "")]
    public async Task Takes_the_permissions_for_this_service_only(string access, string expected)
    {
        using var client = Platform.Host.WithToken(PlatformHost.Token([], access: access));
        Assert.Equal(expected, string.Join(' ', (await Get<MeAnswer>("me", client)).Permissions));
    }

    public static TheoryData<string> WrongTokens()
    {
        string[] edit = ["edit"];
        using var rsa = RSA.Create(2048);
        var foreign = new SigningCredentials(new RsaSecurityKey(rsa.ExportParameters(true)) { KeyId = "test" }, SecurityAlgorithms.RsaSha256);
        var symmetric = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64))) { KeyId = "test" }, SecurityAlgorithms.HmacSha256);
        var good = PlatformHost.Token(edit).Split('.');
        var none = Base64UrlEncoder.Encode("""{"alg":"none","typ":"JWT"}""");
        return
        [
            PlatformHost.Token(edit, issuer: "https://other.example"),
            PlatformHost.Token(edit, audience: "other"),
            PlatformHost.Token(edit, lifetime: TimeSpan.FromMinutes(-2)),
            PlatformHost.Token(edit, credentials: foreign),
            PlatformHost.Token(edit, credentials: symmetric),
            $"{none}.{good[1]}.",
            $"{good[0]}.{good[1]}.",
            "nonsense",
        ];
    }

    [Theory]
    [MemberData(nameof(WrongTokens))]
    public async Task Accepts_only_tokens_of_the_provider_for_this_service(string token)
    {
        using var client = Platform.Host.WithToken(token);
        await Fails(await client.GetAsync("/api/v1/me"), HttpStatusCode.Unauthorized, "unauthenticated");
    }

    [Fact]
    public async Task Unknown_addresses_of_the_service_never_show_the_page()
    {
        foreach (var path in new[] { "/api/v1/nothing", "/api", "/auth/nothing", "/health/nothing", $"/api/v1/places/no-id" })
        {
            await Fails(await Reader.GetAsync(path), HttpStatusCode.NotFound, "not_found");
        }
    }

    [Fact]
    public async Task Describes_itself()
    {
        var description = JsonDocument.Parse(await Reader.GetStringAsync("/api/v1/openapi.json")).RootElement;
        Assert.True(description.GetProperty("paths").TryGetProperty("/api/v1/places/{id}/merge", out _));
        Assert.Contains("expectedRevision",
            description.GetProperty("components").GetProperty("schemas").GetProperty("MergePlace").GetProperty("required").EnumerateArray().Select(r => r.GetString()));
    }

    [Fact]
    public async Task Every_answer_carries_the_security_headers()
    {
        var headers = (await Reader.GetAsync("/api/v1/me")).Headers;
        var policy = headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("img-src 'self' data: blob: https://upload.wikimedia.org https://thumb.wikimedia.org;", policy);
        Assert.Contains("connect-src 'self' https://tiles.openfreemap.org;", policy);
        Assert.Equal("nosniff", headers.GetValues("X-Content-Type-Options").Single());
        Assert.True(headers.CacheControl!.NoStore);
        // The exception handler starts the answer anew.
        Assert.True((await Reader.GetAsync("/api/v1/places")).Headers.Contains("Content-Security-Policy"));
    }

    [Theory]
    [InlineData("https://tiles.example/planet", "https://tiles.example")]
    [InlineData("http://localhost:8080/fonts/{fontstack}/{range}.pbf", "http://localhost:8080")]
    public void Allows_the_sources_of_the_map(string url, string source) => Assert.Equal(source, WebDefaults.MapSource(url));

    [Fact]
    public void Refuses_a_map_that_would_change_the_policy() =>
        Assert.Throws<InvalidOperationException>(() => WebDefaults.MapSource("https://tiles.example; script-src */planet"));

    [Theory]
    [InlineData("/places?q=a", true)]
    [InlineData("//evil.example", false)]
    [InlineData("/\\evil.example", false)]
    [InlineData("https://evil.example", false)]
    [InlineData("/\t/evil.example", false)]
    [InlineData(null, false)]
    public void A_sign_in_leads_back_to_this_site(string? url, bool local) => Assert.Equal(local, IdentitySetup.IsLocal(url));
}
