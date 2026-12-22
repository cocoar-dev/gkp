using System.Text.RegularExpressions;
using Gkp.Platform.Agents;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;

namespace Gkp.Platform.Hosting;

/// <summary>Headers and files of the user interface.</summary>
internal static partial class WebDefaults
{
    /// <summary>What belongs to the service and not to the user interface.</summary>
    private static readonly string[] Service = ["/api", "/auth", "/health", AgentEndpoint.Path, "/.well-known"];

    public static void UseSecurityHeaders(this WebApplication app, MapSettings map)
    {
        var tiles = TileSource(map.TileUrl);
        var images = string.Join(' ', Attributes.ImageHosts.Select(host => $"https://{host}"));
        // Leaflet and the components position elements with inline styles.
        var policy = $"default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob: {tiles} {images}; "
            + $"font-src 'self' data:; connect-src 'self' {tiles}; worker-src 'self' blob:; object-src 'none'; base-uri 'self'; "
            + "form-action 'self'; frame-ancestors 'none'";
        app.Use((http, next) =>
        {
            // Late, because an answer to a failure starts with empty headers.
            http.Response.OnStarting(() =>
            {
                var headers = http.Response.Headers;
                headers.ContentSecurityPolicy = policy;
                headers.XContentTypeOptions = "nosniff";
                // Tile servers ask to see which site uses them.
                headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
                headers["Permissions-Policy"] = "geolocation=(self), camera=(), microphone=()";
                headers["Cross-Origin-Opener-Policy"] = "same-origin";
                if (IsService(http.Request.Path))
                {
                    headers.CacheControl = "no-store";
                }

                return Task.CompletedTask;
            });
            return next(http);
        });
    }

    public static void MapUserInterface(this WebApplication app)
    {
        // Paths of the service that do not exist must not answer with the page.
        foreach (var prefix in Service)
        {
            app.Map(prefix + "/{**path}", IResult () => throw ProblemException.NotFound("There is no such address.")).AllowAnonymous().ExcludeFromDescription();
        }

        app.MapFallbackToFile("index.html", new StaticFileOptions { OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache" })
            .AllowAnonymous();
    }

    internal static StaticFileOptions Files { get; } = new()
    {
        OnPrepareResponse = context => context.Context.Response.Headers.CacheControl =
            // Vite names these files by their content.
            context.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache",
    };

    private static bool IsService(PathString path) => Service.Any(prefix => path.StartsWithSegments(prefix));

    /// <summary>The origin of the tiles for the policy. <c>{s}</c> stands for any subdomain.</summary>
    internal static string TileSource(string tileUrl)
    {
        var origin = TileOrigin().Match(tileUrl);
        return origin.Success
            ? origin.Value.Replace("{s}", "*", StringComparison.Ordinal)
            : throw new InvalidOperationException("Map:TileUrl must be an address such as https://tiles.example/{z}/{x}/{y}.png.");
    }

    [GeneratedRegex(@"^https?://(\{s\}\.)?[A-Za-z0-9.-]+(:\d+)?(?=/)")]
    private static partial Regex TileOrigin();
}
