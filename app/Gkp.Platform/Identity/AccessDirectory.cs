using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using Gkp.Platform.Api;

namespace Gkp.Platform.Identity;

/// <summary>
/// Asks the provider who has access, and ends the connection of an agent there. OpenID Connect has no words for that, so this speaks the
/// management API of Modgud (https://github.com/cocoar-dev/modgud). With another provider the administration goes without.
/// </summary>
internal sealed class AccessDirectory(AuthSettings settings, IHttpClientFactory clients, TimeProvider clock, ILogger<AccessDirectory> log)
{
    public const string Client = "directory";

    /// <summary>In a token, the connection it was issued for.</summary>
    internal const string ConnectionClaim = "oi_au_id";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    /// <summary>Longer than any token should count.</summary>
    private static readonly TimeSpan Kept = TimeSpan.FromDays(1);

    /// <summary>The provider issues no new token for these. One that was issued before would count until it expires.</summary>
    private readonly ConcurrentDictionary<string, DateTimeOffset> _ended = new();

    public Task<DirectoryAnswer> Read(CancellationToken cancellationToken) => Ask(async (provider, end) =>
    {
        var scope = await provider.GetFromJsonAsync<Scope>($"{App}/scope", end) ?? throw new JsonException();
        List<Authorization> authorizations = [];
        for (string? after = null; ;)
        {
            var page = await provider.GetFromJsonAsync<Page>($"{App}/authorizations?limit=1000{(after is null ? "" : $"&after={Uri.EscapeDataString(after)}")}", end)
                ?? throw new JsonException();
            authorizations.AddRange(page.Items);
            if ((after = page.NextAfter) is null)
            {
                break;
            }
        }

        return new DirectoryAnswer(
            [.. scope.RootGroups.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).Select(g => new DirectoryGroup(g.Name, g.HasPermissions))],
            [.. scope.Principals.Where(p => p.Type != "group")
                .Select(p => new DirectoryMember(Identifier(p.Id), NameOf(p), p.Type == "person" ? CallerKind.Person : CallerKind.Service))
                .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)],
            // Whoever signed in at the user interface has one for it as well. That is no connection somebody made.
            [.. authorizations.Where(a => a.ClientId is null || a.ClientId != settings.ClientId).OrderByDescending(a => a.CreatedAt)
                .Select(a => new Connection(a.Id, a.Subject, a.ClientId, a.CreatedAt))]);
    }, cancellationToken);

    /// <summary>The agent has to be connected again, and every token it already has stops to count here.</summary>
    public Task Disconnect(Guid connection, ClaimsPrincipal user, CancellationToken cancellationToken) => Ask(async (provider, end) =>
    {
        using var answer = await provider.DeleteAsync($"{App}/authorizations/{connection}", end);
        if (answer.StatusCode == HttpStatusCode.NotFound)
        {
            throw ProblemException.NotFound("There is no such connection.");
        }

        answer.EnsureSuccessStatusCode();
        var now = clock.GetUtcNow();
        foreach (var (known, at) in _ended)
        {
            if (now - at > Kept)
            {
                _ended.TryRemove(known, out _);
            }
        }

        _ended[connection.ToString()] = now;
        log.LogInformation("{User} ended the connection {Connection}.", user.Identifier(), connection);
        return true;
    }, cancellationToken);

    /// <summary>Whether a token was issued for a connection that ended since the start of the service.</summary>
    public bool HasEnded(ClaimsPrincipal? token) => token?.FindFirst(ConnectionClaim) is { } claim && _ended.ContainsKey(claim.Value);

    private string App => $"api/app/{Uri.EscapeDataString(settings.Directory.App!)}";

    private async Task<T> Ask<T>(Func<HttpClient, CancellationToken, Task<T>> question, CancellationToken cancellationToken)
    {
        if (!settings.HasDirectory)
        {
            throw ProblemException.NotFound("This service cannot ask the identity provider who has access.");
        }

        using var end = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        end.CancelAfter(Patience);
        try
        {
            using var provider = clients.CreateClient(Client);
            provider.BaseAddress = new($"{settings.Authority!.TrimEnd('/')}/");
            using var answer = await provider.PostAsync("connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = settings.Directory.ClientId!,
                ["client_secret"] = settings.Directory.ClientSecret!,
                ["scope"] = "modgud.management",
                ["resource"] = "urn:modgud:management-api",
            }), end.Token);
            var token = await answer.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(end.Token);
            provider.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.GetProperty("access_token").GetString());
            return await question(provider, end.Token);
        }
        catch (Exception exception) when (exception is not ProblemException && !cancellationToken.IsCancellationRequested)
        {
            log.LogWarning(
                "The provider did not say who has access ({Kind}, status {Status}).", exception.GetType().Name, (int?)(exception as HttpRequestException)?.StatusCode);
            throw ProblemException.Unavailable("The identity provider does not say who has access.");
        }
    }

    /// <summary>As in a token. Here the provider writes the same number in 22 letters.</summary>
    private static string Identifier(string id) => (Guid.TryParse(id, out var guid) ? guid : new(Base64Url.DecodeFromChars(id))).ToString();

    /// <summary>As people read it in a token: without the initials that the provider puts before the name.</summary>
    private static string NameOf(Principal principal) =>
        principal.Type == "person" && $"{principal.Firstname} {principal.Lastname}".Trim() is { Length: > 0 } name ? name : principal.AccountName ?? principal.DisplayName;

    private sealed record Scope(IReadOnlyList<RootGroup> RootGroups, IReadOnlyList<Principal> Principals);

    private sealed record RootGroup(string Name, bool HasPermissions);

    private sealed record Principal(string Id, string Type, string DisplayName, string? AccountName, string? Firstname, string? Lastname);

    private sealed record Page(IReadOnlyList<Authorization> Items, string? NextAfter);

    private sealed record Authorization(string Id, string Subject, string? ClientId, DateTimeOffset CreatedAt);
}
