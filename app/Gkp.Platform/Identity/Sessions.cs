using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Gkp.Platform.Api;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Gkp.Platform.Identity;

/// <summary>
/// The sessions of the user interface. They live in this process and end with it, and a browser only holds the key of its own.
/// While somebody works, the provider is asked every minute what that person may do. It ends the session of an account that is locked.
/// </summary>
internal sealed class Sessions(
    IOptionsMonitor<OpenIdConnectOptions> provider, AuthSettings settings, Permissions permissions, TimeProvider clock, ILogger<Sessions> log)
    : ITicketStore, IDisposable
{
    /// <summary>The item of a new session with the token that asks the provider again. Without one the permissions stay as they are.</summary>
    public const string RefreshToken = "refresh_token";

    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    /// <summary>How long a request waits for the provider. After that the last permissions hold until it answers.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    /// <summary>How long the provider may take. Its answer holds the only refresh token that still counts, so it is worth the wait.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly MemoryCache _sessions = new(new MemoryCacheOptions());

    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var key = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        await RenewAsync(key, ticket);
        return key;
    }

    public Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        _sessions.Set(key, new Session(ticket, clock.GetUtcNow()), ticket.Properties.ExpiresUtc!.Value);
        return Task.CompletedTask;
    }

    /// <returns>Null when the session ended.</returns>
    public async Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        if (!_sessions.TryGetValue(key, out Session? session))
        {
            return null;
        }

        Task check;
        lock (session!)
        {
            // Requests at the same time wait for one answer: a refresh token counts only once.
            var now = clock.GetUtcNow();
            if (session.RefreshToken is not null && now - session.CheckedAt >= Interval)
            {
                (session.CheckedAt, session.Check) = (now, Wait(Check(key, session)));
            }

            check = session.Check;
        }

        await check;
        return session.Ticket;
    }

    public Task RemoveAsync(string key)
    {
        _sessions.Remove(key);
        return Task.CompletedTask;
    }

    public void Dispose() => _sessions.Dispose();

    private async Task Wait(Task check)
    {
        try
        {
            await check.WaitAsync(Patience);
        }
        catch (TimeoutException)
        {
            log.LogWarning("The provider takes long to say what somebody may do. The last permissions hold until then.");
        }
    }

    private async Task Check(string key, Session session)
    {
        var options = provider.Get(IdentitySetup.Provider);
        using var end = new CancellationTokenSource(Limit);
        try
        {
            var addresses = await options.ConfigurationManager!.GetConfigurationAsync(end.Token);
            using var answer = await options.Backchannel.PostAsync(addresses.TokenEndpoint, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = session.RefreshToken!,
                ["client_id"] = settings.ClientId!,
                ["client_secret"] = settings.ClientSecret ?? "",
            }), end.Token);
            if (answer.StatusCode == HttpStatusCode.BadRequest && Text(await Json(answer, end.Token), "error") == "invalid_grant")
            {
                End(key, session);
                return;
            }

            var tokens = await Json(answer.EnsureSuccessStatusCode(), end.Token);
            // Kept before anything else can fail, because the one before may not count any more.
            session.RefreshToken = Text(tokens, "refresh_token") ?? session.RefreshToken;

            using var question = new HttpRequestMessage(HttpMethod.Get, addresses.UserInfoEndpoint);
            question.Headers.Authorization = new AuthenticationHeaderValue(IdentitySetup.Bearer, Text(tokens, "access_token"));
            using var about = await options.Backchannel.SendAsync(question, end.Token);
            var said = await Json(about.EnsureSuccessStatusCode(), end.Token);
            var identity = new ClaimsIdentity();
            foreach (var action in options.ClaimActions)
            {
                action.Run(said, identity, IdentitySetup.Provider);
            }

            var user = IdentitySetup.Used(new(identity), settings, permissions);
            if (session.Ticket is not { } ticket || user.Identifier() != ticket.Principal.Identifier())
            {
                End(key, session);
                return;
            }

            session.Ticket = new(user, ticket.Properties, ticket.AuthenticationScheme);
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            log.LogWarning("The provider did not say again what somebody may do ({Kind}). The last permissions hold.", exception.GetType().Name);
        }
    }

    private void End(string key, Session session)
    {
        session.Ticket = null;
        _sessions.Remove(key);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage answer, CancellationToken cancellationToken) =>
        await answer.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);

    private static string? Text(JsonElement answer, string name) =>
        answer.ValueKind == JsonValueKind.Object && answer.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private sealed class Session(AuthenticationTicket ticket, DateTimeOffset checkedAt)
    {
        /// <summary>Null when the provider ended it. Requests that already found the session still see that.</summary>
        public AuthenticationTicket? Ticket { get; set; } = ticket;

        public string? RefreshToken { get; set; } = ticket.Properties.Items.TryGetValue(Sessions.RefreshToken, out var token) ? token : null;

        public DateTimeOffset CheckedAt { get; set; } = checkedAt;

        public Task Check { get; set; } = Task.CompletedTask;
    }
}
