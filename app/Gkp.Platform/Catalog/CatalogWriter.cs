using Gkp.Platform.Api;
using Npgsql;

namespace Gkp.Platform.Catalog;

/// <param name="Actor">Who is responsible for the change.</param>
/// <param name="Action">What was done, such as <c>create</c> or <c>merge</c>.</param>
public sealed record ChangeReason(string Actor, string Action, string? Note = null);

/// <summary>
/// The only way to change the catalog. Changes run one after the other, so each one sees everything the one before did,
/// and what it checks stays true until it is committed.
/// </summary>
public sealed class CatalogWriter(NpgsqlDataSource database, PlaceResolver resolver, TimeProvider clock)
{
    private const long Lock = 0x676B70_0001;

    /// <summary>How long a request waits for the change before it, which can be a large import.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    /// <param name="change">Works on the connection of the change and names the places it affected. An exception undoes everything.</param>
    /// <param name="wait">Waits as long as it takes instead of giving up after some seconds. For work in the background.</param>
    public async Task<T> Write<T>(ChangeReason reason, Func<CatalogChange, Task<T>> change, CancellationToken cancellationToken, bool wait = false)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);
        // Read committed: every statement after the lock sees what the previous change committed.
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken);
        await TakeLock(connection, wait, cancellationToken);
        var revision = await connection.Scalar<long>(
            "insert into catalog.revision (created_at, actor, action, note) values ($1, $2, $3, $4) returning id",
            cancellationToken, clock.GetUtcNow(), reason.Actor, reason.Action, reason.Note);

        var current = new CatalogChange(connection, revision, clock.GetUtcNow(), resolver, cancellationToken);
        var result = await change(current);
        await current.Resolve();
        if (current.Place is { } place)
        {
            await connection.Execute("update catalog.revision set place_id = $2 where id = $1", cancellationToken, revision, place);
        }

        // Checks the references to new places here and not in the commit. After a large import that takes longer than
        // a commit may last, and a commit that times out leaves open whether it happened.
        await connection.ExecuteLong("set constraints all immediate", cancellationToken);
        // Not cancelled half way: the caller could not tell whether the change happened.
        await transaction.CommitAsync(CancellationToken.None);
        return result;
    }

    private static async Task TakeLock(NpgsqlConnection connection, bool wait, CancellationToken cancellationToken)
    {
        // Compiling a statement takes longer than any of the short ones here.
        await connection.Execute(
            "select set_config('jit', 'off', true), set_config('lock_timeout', $1, true)", cancellationToken, wait ? "0" : $"{Patience.TotalMilliseconds:0}ms");
        try
        {
            await using var command = connection.Command("select pg_advisory_xact_lock($1)", Lock);
            command.CommandTimeout = 0;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            throw ProblemException.Unavailable("Another change of the catalog is still running. Try again in a moment.");
        }
    }
}

/// <summary>A change that is being made. Everything runs on its connection and inside its transaction.</summary>
public sealed class CatalogChange(
    NpgsqlConnection connection, long revision, DateTimeOffset now, PlaceResolver resolver, CancellationToken cancellationToken)
{
    private readonly HashSet<Guid> _affected = [];

    public NpgsqlConnection Connection { get; } = connection;

    public long Revision { get; } = revision;

    /// <summary>The time of the change, taken after the lock. Entries that expire until then no longer count.</summary>
    public DateTimeOffset Now { get; } = now;

    public CancellationToken CancellationToken { get; } = cancellationToken;

    /// <summary>The place the change is about. Null when it is about many, such as an import.</summary>
    internal Guid? Place { get; private set; }

    /// <summary>Names the place that a person changes, which may affect others as well.</summary>
    public void About(Guid place) => Place = place;

    /// <summary>
    /// Names places whose entries, records or merges this change touched. A place that does not exist yet
    /// comes into being when it is resolved.
    /// </summary>
    public void Affect(params IEnumerable<Guid> places) => _affected.UnionWith(places);

    /// <summary>
    /// Derives the facts of the places affected since the last call and gives the number of places that changed.
    /// The writer calls it before the commit; earlier only where the number is needed.
    /// </summary>
    public async Task<int> Resolve()
    {
        var places = _affected.ToArray();
        _affected.Clear();
        return places.Length == 0 ? 0 : await resolver.Resolve(this, places);
    }
}
