using Gkp.Platform.Agents;
using Gkp.Platform.Identity;
using Microsoft.AspNetCore.Authorization;

namespace Gkp.Platform.Administration;

/// <param name="Day">In UTC.</param>
/// <param name="Connection">What the token was issued for, when it says so.</param>
internal sealed record UsageKey(string Identifier, string Way, string? Client, DateOnly Day, string? Connection = null);

/// <summary>What is known about some requests with the same key. The name and the permissions are those of the last one.</summary>
internal sealed record Usage(string? Name, IReadOnlyList<string> Permissions, DateTimeOffset FirstAt, DateTimeOffset LastAt, long Requests)
{
    public Usage And(Usage other)
    {
        var (earlier, later) = LastAt <= other.LastAt ? (this, other) : (other, this);
        return new(
            later.Name ?? earlier.Name, later.Permissions, FirstAt < other.FirstAt ? FirstAt : other.FirstAt, later.LastAt, Requests + other.Requests);
    }
}

/// <summary>
/// Counts who uses the service. A request only adds to a number in memory, and <see cref="UsageRecording"/> writes the numbers later.
/// It never notes an address, a path or what somebody looked for.
/// </summary>
internal sealed class UsageCounter
{
    public const string Web = "web";
    public const string Agent = "agent";
    public const string Api = "api";

    /// <summary>So many callers a day need a database that is away for long. Those beyond are not counted, instead of using up the memory.</summary>
    internal const int MaxKeys = 10_000;

    private readonly Lock _lock = new();
    private Dictionary<UsageKey, Usage> _counted = [];

    /// <summary>Also those that are being written, because they come back when that fails.</summary>
    private int _keys;
    private long _missed;

    public void Count(UsageKey key, Usage usage)
    {
        lock (_lock)
        {
            if (_counted.TryGetValue(key, out var known))
            {
                _counted[key] = known.And(usage);
            }
            else if (_keys < MaxKeys)
            {
                _counted[key] = usage;
                _keys++;
            }
            else
            {
                _missed++;
            }
        }
    }

    /// <summary>Hands out what was counted since the last call. <see cref="Settle"/> has to follow.</summary>
    /// <returns>The numbers, and how many requests were not counted.</returns>
    public (IReadOnlyList<KeyValuePair<UsageKey, Usage>> Counted, long Missed) Take()
    {
        lock (_lock)
        {
            var taken = (_counted.ToArray(), _missed);
            (_counted, _missed) = ([], 0);
            return taken;
        }
    }

    /// <summary>Forgets the first ones of <paramref name="taken"/>, which are written, and counts the others on.</summary>
    public void Settle(IReadOnlyList<KeyValuePair<UsageKey, Usage>> taken, int written)
    {
        lock (_lock)
        {
            _keys -= written;
            foreach (var (key, usage) in taken.Skip(written))
            {
                if (_counted.TryGetValue(key, out var since))
                {
                    _counted[key] = usage.And(since);
                    _keys--;
                }
                else
                {
                    _counted[key] = usage;
                }
            }
        }
    }
}

internal static class UsageCount
{
    /// <summary>
    /// Comes after the authorization, so that it only counts who was let in. An account without a permission may only ask who it is, and
    /// is not counted: the provider may have many that have nothing to do with this service.
    /// </summary>
    public static void UseUsageCount(this WebApplication app)
    {
        var counter = app.Services.GetRequiredService<UsageCounter>();
        var permissions = app.Services.GetRequiredService<Permissions>();
        var clock = app.Services.GetRequiredService<TimeProvider>();
        app.Use((http, next) =>
        {
            var agent = http.Request.Path.StartsWithSegments(AgentEndpoint.Path);
            if ((agent || http.Request.Path.StartsWithSegments("/api"))
                && http.GetEndpoint() is { } endpoint && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null
                && http.User.Find("sub", "client_id") is { } identifier
                && permissions.Of(http.User) is { Count: > 0 } granted)
            {
                var way = agent ? UsageCounter.Agent
                    : http.User.Identity?.AuthenticationType is IdentitySetup.Provider or DevelopmentHandler.SchemeName ? UsageCounter.Web
                    : UsageCounter.Api;
                var now = clock.GetUtcNow();
                counter.Count(
                    way == UsageCounter.Web
                        ? new(identifier, way, null, DateOnly.FromDateTime(now.UtcDateTime))
                        : new(identifier, way, http.User.Find("client_id", "azp"), DateOnly.FromDateTime(now.UtcDateTime), http.User.Find(AccessDirectory.ConnectionClaim)),
                    new(http.User.Find("name", "preferred_username"), granted, now, now, 1));
            }

            return next(http);
        });
    }
}
