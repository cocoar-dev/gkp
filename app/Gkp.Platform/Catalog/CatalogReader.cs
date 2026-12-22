using System.Data;
using Npgsql;

namespace Gkp.Platform.Catalog;

/// <summary>One state of the catalog. Everything an answer says is read from the same one.</summary>
public sealed record CatalogSnapshot(NpgsqlConnection Connection, long Revision, CancellationToken CancellationToken);

public sealed class CatalogReader(NpgsqlDataSource database)
{
    public async Task<T> Read<T>(Func<CatalogSnapshot, Task<T>> read, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var revision = await connection.Scalar<long>(
            "set transaction read only; set local jit = off; select coalesce(max(id), 0) from catalog.revision", cancellationToken);
        var result = await read(new(connection, revision, cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return result;
    }
}
