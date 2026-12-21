using System.Security.Claims;
using Gkp.Platform.Api;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.IdentityModel.Tokens;

namespace Gkp.Platform.Identity;

internal static class IdentitySetup
{
    public const string Bearer = JwtBearerDefaults.AuthenticationScheme;
    public const string Cookie = "cookie";
    public const string Provider = "oidc";

    /// <summary>Chooses between bearer token and session.</summary>
    private const string Any = "any";

    private const string ChangeHeader = "X-GKP-Request";

    private static readonly string[] Algorithms = [SecurityAlgorithms.RsaSha256, SecurityAlgorithms.EcdsaSha256];
    private static readonly TimeSpan Session = TimeSpan.FromHours(8);

    public static void AddIdentity(this WebApplicationBuilder builder)
    {
        var settings = builder.Configuration.GetSection("Auth").Get<AuthSettings>() ?? new();
        settings.Validate(builder.Environment);
        var permissions = new Permissions(settings);
        builder.Services.AddSingleton(settings).AddSingleton(permissions);
        // Sessions end with the process. The next request signs in again at the provider, and no key needs a place to be kept.
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();

        var authorization = builder.Services.AddAuthorizationBuilder();
        foreach (var permission in Permissions.All)
        {
            authorization.AddPolicy(permission, p => p.RequireAuthenticatedUser().RequireAssertion(c => permissions.Has(c.User, permission)));
        }

        // An endpoint that names no permission needs one nevertheless.
        authorization.SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser().RequireAssertion(c => permissions.Has(c.User, Permissions.Read)).Build());

        if (settings.Authority is null or "")
        {
            builder.Services.AddAuthentication(DevelopmentHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, DevelopmentHandler>(DevelopmentHandler.SchemeName, null);
            return;
        }

        var interactive = !string.IsNullOrWhiteSpace(settings.ClientId);
        var authentication = builder.Services.AddAuthentication(Any)
            .AddPolicyScheme(Any, null, o => o.ForwardDefaultSelector = http => interactive && !HasToken(http) ? Cookie : Bearer)
            .AddJwtBearer(Bearer, o => AcceptTokens(o, settings));
        if (interactive)
        {
            authentication.AddCookie(Cookie, KeepSession).AddOpenIdConnect(Provider, o => SignIn(o, settings));
        }
    }

    /// <summary>
    /// A browser sends the session along with requests that other sites cause, but no site can add this header to them.
    /// A bearer token is never sent on its own.
    /// </summary>
    public static void UseChangeHeader(this WebApplication app) => app.Use(async (http, next) =>
    {
        var changes = !(HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method) || HttpMethods.IsOptions(http.Request.Method));
        if (changes && !HasToken(http) && http.Request.Headers[ChangeHeader] != "1")
        {
            throw new ProblemException(StatusCodes.Status403Forbidden, "forbidden", $"A change needs the header '{ChangeHeader}: 1'.");
        }

        await next(http);
    });

    public static void MapIdentity(this WebApplication app)
    {
        var settings = app.Services.GetRequiredService<AuthSettings>();
        app.MapGet("/auth/sign-in", async (HttpContext http, string? returnUrl) =>
        {
            var target = IsLocal(returnUrl) ? returnUrl! : "/";
            if (string.IsNullOrWhiteSpace(settings.Authority))
            {
                http.Response.Redirect(target);
                return;
            }

            if (string.IsNullOrWhiteSpace(settings.ClientId))
            {
                throw ProblemException.NotFound("This service has no sign-in. Use a bearer token.");
            }

            try
            {
                await http.ChallengeAsync(Provider, new() { RedirectUri = target });
            }
            catch (InvalidOperationException) when (!http.Response.HasStarted)
            {
                throw ProviderUnavailable();
            }
        }).AllowAnonymous().ExcludeFromDescription();

        app.MapPost("/auth/sign-out", async (HttpContext http) =>
        {
            if (!string.IsNullOrWhiteSpace(settings.Authority) && !string.IsNullOrWhiteSpace(settings.ClientId))
            {
                await http.SignOutAsync(Cookie);
            }

            return Results.NoContent();
        }).AllowAnonymous().ExcludeFromDescription();
    }

    /// <summary>Only a path of this site, so that a link to the sign-in cannot lead somewhere else.</summary>
    internal static bool IsLocal(string? url) =>
        url is ['/', ..] && !url.StartsWith("//", StringComparison.Ordinal) && !url.Contains('\\') && !url.Any(char.IsControl);

    private static bool HasToken(HttpContext http) =>
        http.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);

    private static void AcceptTokens(JwtBearerOptions options, AuthSettings settings)
    {
        options.Authority = settings.Authority;
        options.RequireHttpsMetadata = !settings.AllowHttpAuthority;
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new()
        {
            ValidAudience = settings.Audience,
            ValidAlgorithms = Algorithms,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = "name",
        };
        options.Events = new()
        {
            OnAuthenticationFailed = context => context.Exception is SecurityTokenException or ArgumentException
                ? Task.CompletedTask
                : throw ProviderUnavailable(),
        };
    }

    private static void KeepSession(CookieAuthenticationOptions options)
    {
        options.Cookie.Name = "__Host-gkp";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.Path = "/";
        // Permissions are read at the sign-in. A session that renews itself would keep them forever.
        options.ExpireTimeSpan = Session;
        options.SlidingExpiration = false;
        // The API answers with a status, the user interface decides when to sign in.
        options.Events.OnRedirectToLogin = context => Status(context, StatusCodes.Status401Unauthorized);
        options.Events.OnRedirectToAccessDenied = context => Status(context, StatusCodes.Status403Forbidden);

        static Task Status(RedirectContext<CookieAuthenticationOptions> context, int status)
        {
            context.Response.StatusCode = status;
            return Task.CompletedTask;
        }
    }

    private static void SignIn(OpenIdConnectOptions options, AuthSettings settings)
    {
        options.Authority = settings.Authority;
        options.RequireHttpsMetadata = !settings.AllowHttpAuthority;
        options.ClientId = settings.ClientId;
        options.ClientSecret = settings.ClientSecret;
        options.SignInScheme = Cookie;
        options.CallbackPath = "/auth/callback";
        options.ResponseType = "code";
        options.ResponseMode = "query";
        options.UsePkce = true;
        options.SaveTokens = false;
        options.GetClaimsFromUserInfoEndpoint = true;
        options.MapInboundClaims = false;
        options.NonceCookie.SameSite = SameSiteMode.Lax;
        options.CorrelationCookie.SameSite = SameSiteMode.Lax;
        options.TokenValidationParameters.ValidAlgorithms = Algorithms;
        options.TokenValidationParameters.NameClaimType = "name";
        options.ClaimActions.MapUniqueJsonKey("name", "name");
        options.ClaimActions.MapUniqueJsonKey("preferred_username", "preferred_username");
        options.ClaimActions.MapJsonKey(settings.PermissionClaim, settings.PermissionClaim);
        options.Scope.Clear();
        foreach (var scope in settings.Scope.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            options.Scope.Add(scope);
        }

        options.Events = new()
        {
            OnTicketReceived = context =>
            {
                // The cookie holds what this service uses and nothing else the provider said.
                string[] used = ["sub", "name", "preferred_username", settings.PermissionClaim];
                context.Principal = new(new ClaimsIdentity(context.Principal!.Claims.Where(c => used.Contains(c.Type)), Provider, "name", null));
                return Task.CompletedTask;
            },
            OnRemoteFailure = context =>
            {
                context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(IdentitySetup))
                    .LogWarning("A sign-in failed ({Kind}).", context.Failure?.GetType().Name);
                context.Response.Redirect("/?signIn=failed");
                context.HandleResponse();
                return Task.CompletedTask;
            },
        };
    }

    private static ProblemException ProviderUnavailable() => ProblemException.Unavailable("The identity provider is not available.");
}
