using Gkp.Platform.Api;
using Gkp.Platform.Catalog;

namespace Gkp.Platform.Administration;

/// <summary>Who uses the service, as <see cref="UsageRecording"/> wrote it.</summary>
public sealed class CallerReader(CatalogReader catalog, TimeProvider clock)
{
    /// <summary>With today.</summary>
    private const int Days = 30;

    /// <returns>Who came last is the first one.</returns>
    public Task<IReadOnlyList<CallerInfo>> Read(CancellationToken cancellationToken) => catalog.Read(async snapshot =>
    {
        var first = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(1 - Days);
        var uses = (await snapshot.Connection.Query("""
            select identifier, way, client, max(last_at), sum(requests)::bigint from access.use where day >= $1
            group by identifier, way, client order by 4 desc, 2, 3
            """, row => (
                Caller: row.GetString(0),
                Use: new CallerUse(row.GetString(1), row.Optional<string>(2), row.GetFieldValue<DateTimeOffset>(3), row.GetInt64(4))),
            snapshot.CancellationToken, first)).ToLookup(u => u.Caller, u => u.Use);
        var days = (await snapshot.Connection.Query(
            "select identifier, day, sum(requests)::bigint from access.use where day >= $1 group by identifier, day order by day",
            row => (Caller: row.GetString(0), Day: new CallerDay(row.GetFieldValue<DateOnly>(1), row.GetInt64(2))),
            snapshot.CancellationToken, first)).ToLookup(d => d.Caller, d => d.Day);

        return (IReadOnlyList<CallerInfo>)await snapshot.Connection.Query(
            "select identifier, name, interactive or name is not null, permissions, first_at, last_at from access.caller order by last_at desc, identifier",
            row => new CallerInfo(
                row.GetString(0), row.Optional<string>(1), row.GetBoolean(2) ? CallerKind.Person : CallerKind.Service, row.GetFieldValue<string[]>(3),
                row.GetFieldValue<DateTimeOffset>(4), row.GetFieldValue<DateTimeOffset>(5), [.. uses[row.GetString(0)]], [.. days[row.GetString(0)]]),
            snapshot.CancellationToken);
    }, cancellationToken);

    /// <summary>Adds to what the provider says which client a connection has and when it was used.</summary>
    public Task<DirectoryAnswer> Complete(DirectoryAnswer directory, CancellationToken cancellationToken) => catalog.Read(async snapshot =>
    {
        var used = (await snapshot.Connection.Query(
            "select id, client, last_at from access.connection where id = any($1)",
            row => (Id: row.GetString(0), Client: row.Optional<string>(1), LastAt: row.GetFieldValue<DateTimeOffset>(2)),
            snapshot.CancellationToken, (object)directory.Connections.Select(c => c.Id).ToArray())).ToDictionary(c => c.Id);
        return directory with
        {
            Connections = [.. directory.Connections.Select(c => used.TryGetValue(c.Id, out var use) ? c with { Client = c.Client ?? use.Client, LastAt = use.LastAt } : c)],
        };
    }, cancellationToken);
}
