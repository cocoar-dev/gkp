using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Npgsql;

namespace Gkp.Platform.Importing;

/// <summary>Decides about sealed batches and publishes them, for the API and for the command line alike.</summary>
public sealed class BatchPublisher(
    NpgsqlDataSource database, CatalogWriter writer, CatalogEngine engine, Reference reference, RecordMatching matching, TimeProvider clock,
    ILogger<BatchPublisher> log)
{
    private const int KeptBatches = 2;
    private const int MaxNote = 1_000;

    private readonly SemaphoreSlim _requested = new(0);

    /// <summary>Puts the batch in the queue. From then on it is published, also when the service restarts in between.</summary>
    public async Task Request(long batch, string actor, bool force, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);
        await Decide(connection, batch, """
            update catalog.batch set status = 'publishing', decided_by = $2, failure = null
            where id = $1 and (status = 'checked' or status = 'blocked' and $3)
            """, status => status == "blocked" ? "The findings forbid to publish the batch. It takes 'force' to do it anyway." : $"The batch is {status} already.",
            cancellationToken, actor, force);
        _requested.Release();
    }

    public async Task Reject(long batch, string actor, string? note, CancellationToken cancellationToken)
    {
        note = string.IsNullOrWhiteSpace(note) ? null : Attributes.Text("note", note, MaxNote, multiline: true);
        await using var connection = await database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await Decide(connection, batch, """
            update catalog.batch set status = 'rejected', decided_by = $2, decision_note = $3, rejected_at = $4, failure = null
            where id = $1 and status in ('checked', 'blocked')
            """, status => $"The batch is {status} already.", cancellationToken, actor, note, clock.GetUtcNow());
        await connection.ExecuteLong("delete from catalog.batch_record where batch_id = $1", cancellationToken, batch);
        await transaction.CommitAsync(CancellationToken.None);
    }

    /// <summary>Waits until somebody requests a batch, or for the given time.</summary>
    internal Task WaitForRequest(TimeSpan patience, CancellationToken cancellationToken) => _requested.WaitAsync(patience, cancellationToken);

    /// <summary>The batches in the queue, the first one first.</summary>
    internal async Task<IReadOnlyList<long>> Queue(CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);
        return await connection.Query("select id from catalog.batch where status = 'publishing' order by id", row => row.GetInt64(0), cancellationToken);
    }

    /// <summary>
    /// Publishes a batch of the queue. When that fails, the catalog stays as it was and the batch says why. Only a database that
    /// is not available and a cancellation leave the batch in the queue.
    /// </summary>
    internal async Task Publish(long batch, CancellationToken cancellationToken)
    {
        try
        {
            await Import(batch, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException && !IsUnavailable(exception))
        {
            if (exception is not ProblemException)
            {
                log.LogError(exception, "Batch {Batch} could not be published.", batch);
            }

            await Fail(batch, exception is ProblemException ? exception.Message : "The import failed. The log of the service says why.", cancellationToken);
        }
    }

    /// <summary>
    /// Whether it helps to try again later. A full disk does not get better by filling it again, and a statement that took too long
    /// will do so again. When it was the connection after all, the failure cannot be noted either, and the batch stays in the queue.
    /// </summary>
    internal static bool IsUnavailable(Exception exception) =>
        exception is NpgsqlException { InnerException: not TimeoutException } database
            && ApiErrors.IsUnavailable(database) && database.SqlState != PostgresErrorCodes.DiskFull;

    private async Task Import(long id, CancellationToken cancellationToken)
    {
        Queued? queued;
        await using (var connection = await database.OpenConnectionAsync(cancellationToken))
        {
            // Waits for a process that is publishing it right now.
            queued = await Find(connection, id, cancellationToken);
        }

        if (queued is null)
        {
            return;
        }

        try
        {
            await writer.Write(new(queued.DecidedBy, "import", $"{queued.Source} {queued.Release} {queued.Region}"), async change =>
            {
                // Another process may have taken it while this one waited for its turn.
                var batch = await Find(change.Connection, id, cancellationToken) ?? throw new NotQueuedException();
                await RequireUnopposed(change.Connection, id, batch, cancellationToken);
                var result = batch.Supplements
                    ? await new SupplementPublication(change, engine, reference, id, batch.Source, batch.Region).Run()
                    : await new BatchPublication(change, engine, reference, matching, id, batch.Source, batch.Region, batch.Release).Run();
                await change.Connection.Execute(
                    "update catalog.batch set status = 'published', published_revision = $2, result = $3::jsonb where id = $1",
                    cancellationToken, id, change.Revision, JsonSerializer.Serialize(result, CatalogEngine.Json));
                await change.Connection.ExecuteLong("""
                    delete from catalog.batch_record where batch_id in (
                      select id from catalog.batch where source_key = $1 and region = $2 and status = 'published'
                      order by published_revision desc offset $3)
                    """, cancellationToken, batch.Source, batch.Region, KeptBatches);
                log.LogInformation("Batch {Batch} is published: {Result}", id, result);
                return true;
            }, cancellationToken, wait: true);
        }
        catch (NotQueuedException)
        {
            // Rolled back with its empty revision.
        }
    }

    /// <summary>
    /// Compares once more with what is published now. Whoever released the batch knew its findings, but not those that
    /// another import caused since then.
    /// </summary>
    private static async Task RequireUnopposed(NpgsqlConnection connection, long id, Queued batch, CancellationToken cancellationToken)
    {
        var findings = await BatchComparison.Compare(connection, id, batch.Findings, cancellationToken);
        if (findings.FirstOrDefault(f => f.Severity == BatchComparison.Blocking
            && !batch.Findings.Any(known => known.Severity == f.Severity && known.Code == f.Code && known.Count >= f.Count)) is { } finding)
        {
            throw ProblemException.Conflict($"Another delivery was published in the meantime. {finding.Code}: {finding.Detail}");
        }
    }

    private async Task Fail(long id, string reason, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (await Find(connection, id, cancellationToken) is not { } batch)
        {
            return;
        }

        log.LogWarning("Batch {Batch} is not published: {Reason}", id, reason);
        var findings = await BatchComparison.Compare(connection, id, batch.Findings, cancellationToken);
        await connection.Execute(
            "update catalog.batch set status = $2, findings = $3::jsonb, failure = $4, decided_by = null where id = $1", cancellationToken,
            id, BatchComparison.IsBlocked(findings) ? "blocked" : "checked", JsonSerializer.Serialize(findings, CatalogEngine.Json), reason);
        await transaction.CommitAsync(CancellationToken.None);
    }

    private static async Task<Queued?> Find(NpgsqlConnection connection, long id, CancellationToken cancellationToken) =>
        (await connection.QueryLong("""
            select b.source_key, b.release, b.region, b.decided_by, b.findings, s.supplements
            from catalog.batch b join catalog.source s on s.key = b.source_key where b.id = $1 and b.status = 'publishing' for update of b
            """, row => new Queued(
                row.GetString(0), row.GetString(1), row.GetString(2), row.GetString(3),
                row.GetFieldValue<JsonElement>(4).Deserialize<Finding[]>(CatalogEngine.Json)!, row.GetBoolean(5)), cancellationToken, id)).SingleOrDefault();

    private static async Task Decide(
        NpgsqlConnection connection, long batch, string update, Func<string, string> refusal, CancellationToken cancellationToken, params object?[] values)
    {
        if (await connection.Execute(update, cancellationToken, [batch, .. values.Select(Typed)]) == 0)
        {
            var status = await connection.Query("select status from catalog.batch where id = $1", row => row.GetString(0), cancellationToken, batch);
            throw status is [var current] ? ProblemException.Conflict(refusal(current)) : BatchReader.Unknown(batch);
        }
    }

    // A null alone has no type the database could infer.
    private static object Typed(object? value) => value ?? new NpgsqlParameter { Value = DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text };

    private sealed record Queued(string Source, string Release, string Region, string DecidedBy, IReadOnlyList<Finding> Findings, bool Supplements);

    private sealed class NotQueuedException : Exception;
}
