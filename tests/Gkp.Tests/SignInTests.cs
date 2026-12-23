using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Gkp.Platform.Administration;
using Gkp.Platform.Api;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Gkp.Tests;

/// <summary>The session of the user interface, with an identity provider that exists only in this process.</summary>
public sealed class SignInTests(DatabaseServer server) : IAsyncLifetime
{
    private readonly Provider _provider = new();
    private PlatformHost _host = null!;
    private HttpClient _browser = null!;

    public async ValueTask InitializeAsync()
    {
        var name = DatabaseServer.NewName();
        await server.Create(name);
        _host = new(server.Name(name))
        {
            Auth = new() { Authority = PlatformHost.Issuer, Audience = PlatformHost.Audience, ClientId = "gkp-ui", ClientSecret = "not-a-secret" },
            Configure = services => services.Configure<OpenIdConnectOptions>("oidc", o =>
            {
                o.Configuration = _provider.Configuration;
                o.BackchannelHttpHandler = _provider;
            }),
        };
        await _host.WaitUntilReady();
        _browser = _host.CreateClient(new() { AllowAutoRedirect = false, HandleCookies = true, BaseAddress = new("https://localhost") });
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        _provider.Dispose();
    }

    private async Task<HttpResponseMessage> SignIn(string returnUrl = "/places")
    {
        var start = await _browser.GetAsync($"/auth/sign-in?returnUrl={Uri.EscapeDataString(returnUrl)}");
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        var asked = HttpUtility.ParseQueryString(start.Headers.Location!.Query);
        Assert.Equal(("code", "S256"), (asked["response_type"], asked["code_challenge_method"]));
        _provider.Nonce = asked["nonce"]!;
        _provider.Challenge = asked["code_challenge"]!;
        return await _browser.GetAsync($"/auth/callback?code=c&state={Uri.EscapeDataString(asked["state"]!)}");
    }

    [Fact]
    public async Task Signs_in_and_out()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _browser.GetAsync("/api/v1/me")).StatusCode);
        var back = await SignIn();
        Assert.Equal((HttpStatusCode.Redirect, "/places"), (back.StatusCode, back.Headers.Location!.OriginalString));
        var cookie = Assert.Single(back.Headers.GetValues("Set-Cookie"), c => c.StartsWith("__Host-gkp=", StringComparison.Ordinal));
        foreach (var attribute in new[] { "path=/", "secure", "samesite=lax", "httponly" })
        {
            Assert.Contains(attribute, cookie, StringComparison.OrdinalIgnoreCase);
        }

        var me = JsonDocument.Parse(await _browser.GetStringAsync("/api/v1/me")).RootElement;
        Assert.Equal("Browser User", me.GetProperty("name").GetString());
        Assert.Equal(["read", "suggest", "edit"], me.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));

        // Another site can cause a request with the cookie, but not with the header.
        var refused = await _browser.PostAsJsonAsync("/api/v1/places", new { entries = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _browser.PostAsync("/auth/sign-out", null)).StatusCode);
        _browser.DefaultRequestHeaders.Add("X-GKP-Request", "1");
        Assert.Equal(HttpStatusCode.BadRequest, (await _browser.PostAsJsonAsync("/api/v1/places", new { entries = Array.Empty<object>() })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await _browser.PostAsync("/auth/sign-out", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _browser.GetAsync("/api/v1/me")).StatusCode);
    }

    [Fact]
    public async Task Takes_the_permissions_for_this_service_from_the_provider()
    {
        _provider.User = new
        {
            sub = "u2",
            name = "Browser User",
            resource_access = new { gkp = new { permissions = new[] { "gkp:edit" } }, other = new { permissions = new[] { "gkp:publish" } } },
        };
        await SignIn();
        var me = JsonDocument.Parse(await _browser.GetStringAsync("/api/v1/me")).RootElement;
        Assert.Equal(["read", "suggest", "edit"], me.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
    }

    [Fact]
    public async Task The_use_of_a_session_is_counted_as_the_user_interface()
    {
        _provider.User = new { sub = "u2", name = "Browser User", permission = new[] { "gkp:admin" } };
        await SignIn();
        // The page is no request to the API.
        await _browser.GetAsync("/");
        await _browser.GetAsync("/api/v1/me");
        await _browser.GetAsync("/api/v1/overview");
        await _host.Services.GetRequiredService<UsageRecording>().Write();
        var caller = Assert.Single(JsonDocument.Parse(await _browser.GetStringAsync("/api/v1/admin/callers")).RootElement.EnumerateArray());
        Assert.Equal(("u2", "Browser User", "person"),
            (caller.GetProperty("id").GetString(), caller.GetProperty("name").GetString(), caller.GetProperty("kind").GetString()));
        var use = Assert.Single(caller.GetProperty("uses").EnumerateArray());
        Assert.Equal(("web", JsonValueKind.Null, 2), (use.GetProperty("way").GetString(), use.GetProperty("client").ValueKind, use.GetProperty("requests").GetInt32()));
    }

    [Fact]
    public async Task The_session_opens_nothing_for_agents()
    {
        await SignIn();
        _browser.DefaultRequestHeaders.Add("X-GKP-Request", "1");
        Assert.Equal(HttpStatusCode.OK, (await _browser.GetAsync("/api/v1/me")).StatusCode);
        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Get })
        {
            var refused = await _browser.SendAsync(new(method, "/mcp") { Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "tools/list" }) });
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
            Assert.Contains("resource_metadata=", refused.Headers.WwwAuthenticate.ToString());
        }
    }

    [Fact]
    public async Task Never_leads_to_another_site() => Assert.Equal("/", (await SignIn("https://evil.example")).Headers.Location!.OriginalString);

    [Fact]
    public async Task A_failed_sign_in_comes_back_to_the_page()
    {
        var answer = await _browser.GetAsync("/auth/callback?code=c&state=forged");
        Assert.Equal((HttpStatusCode.Redirect, "/?signIn=failed"), (answer.StatusCode, answer.Headers.Location!.OriginalString));
        Assert.DoesNotContain("not-a-secret", _host.Log.All);
    }

    private sealed class Provider : HttpMessageHandler
    {
        private readonly ECDsaSecurityKey _key = new(ECDsa.Create(ECCurve.NamedCurves.nistP256)) { KeyId = "ec" };

        public Provider() => Configuration = new()
        {
            Issuer = PlatformHost.Issuer,
            AuthorizationEndpoint = $"{PlatformHost.Issuer}/authorize",
            TokenEndpoint = $"{PlatformHost.Issuer}/token",
            UserInfoEndpoint = $"{PlatformHost.Issuer}/me",
            SigningKeys = { _key },
        };

        public OpenIdConnectConfiguration Configuration { get; }

        public string Nonce { get; set; } = "";

        public string Challenge { get; set; } = "";

        public object User { get; set; } = new { sub = "u2", name = "Browser User", permission = new[] { "gkp:edit", "other:all" } };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/me")
            {
                return Answer(User);
            }

            var form = HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync(cancellationToken));
            Assert.Equal(Challenge, Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]!))));
            var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = PlatformHost.Issuer,
                Audience = "gkp-ui",
                Expires = DateTime.UtcNow.AddMinutes(5),
                Claims = new Dictionary<string, object> { ["sub"] = "u2", ["nonce"] = Nonce },
                SigningCredentials = new(_key, SecurityAlgorithms.EcdsaSha256),
            });
            return Answer(new { id_token = token, access_token = "opaque", token_type = "Bearer", expires_in = 300 });
        }

        private static HttpResponseMessage Answer(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
    }
}
