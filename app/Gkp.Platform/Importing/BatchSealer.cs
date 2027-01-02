using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Npgsql;
using NpgsqlTypes;

namespace Gkp.Platform.Importing;

/// <summary>
/// Takes a complete delivery out of the intake, checks it and keeps a copy the tool cannot change any more.
/// Nothing of it is published, so it needs neither the lock of the catalog nor a revision.
/// </summary>
public sealed class BatchSealer(NpgsqlDataSource database, ClaimCheck check, TimeProvider clock)
{
    private const int BlockSize = 5_000;
    private const int MaxExamples = 5;

    /// <returns>The identifier of the batch.</returns>
    public async Task<long> Seal(long intake, string actor, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        // Until the end nobody can add records to the delivery or seal it a second time.
        var delivery = (await connection.QueryLong("""
            select i.source_key, i.completed_at is not null, i.record_count, s.key is not null, coalesce(s.supplements, false),
              st_dimension(i.area) = 2 and st_isvalid(i.area) and not st_isempty(i.area)
            from intake.batch i left join catalog.source s on s.key = i.source_key where i.id = $1
            for update of i
            """, row => (
                Source: row.GetString(0), Complete: row.GetBoolean(1), Records: row.IsDBNull(2) ? 0 : row.GetInt32(2),
                Known: row.GetBoolean(3), Supplements: row.GetBoolean(4), HasArea: row.GetBoolean(5)), cancellationToken, intake)).SingleOrDefault();
        var reason = delivery switch
        {
            { Source: null } => throw ProblemException.NotFound($"There is no delivery {intake}."),
            { Complete: false } => "The delivery is not complete yet.",
            { Known: false } => $"The catalog does not know the source '{delivery.Source}'.",
            { HasArea: false } => "The area of the delivery is no valid area.",
            _ => null,
        };
        if (reason is not null)
        {
            throw ProblemException.Conflict(reason);
        }

        var batch = await connection.Scalar<long>("""
            insert into catalog.batch (intake_id, source_key, release, region, area, retrieved_at, sealed_at, sealed_by, record_count, status, report)
            select id, source_key, release, region, area, retrieved_at, $2, $3, 0, 'checked', report from intake.batch where id = $1
            returning id
            """, cancellationToken, intake, clock.GetUtcNow(), actor);

        var (delivered, kept) = (0, 0);
        var discarded = new Dictionary<string, int>();
        var unknown = new Dictionary<string, int>();
        for (string? last = null; ;)
        {
            var block = await connection.QueryLong("""
                select external_id, claims, confidence from intake.record
                where batch_id = $1 and ($2::text is null or external_id > $2)
                order by external_id limit $3
                """, row => new DeliveredRecord(row.GetString(0), row.GetFieldValue<JsonElement>(1), row.IsDBNull(2) ? null : row.GetFloat(2)),
                cancellationToken, intake, last, BlockSize);
            if (block.Count == 0)
            {
                break;
            }

            last = block[^1].ExternalId;
            delivered += block.Count;
            var claims = block.AsParallel().AsOrdered().WithCancellation(cancellationToken).Select(r => check.Check(delivery.Source, delivery.Supplements, r)).ToList();
            foreach (var one in claims)
            {
                foreach (var attribute in one.Discarded)
                {
                    discarded[attribute] = discarded.GetValueOrDefault(attribute) + 1;
                }

                if (one.UnknownCategory is { } name)
                {
                    unknown[name] = unknown.GetValueOrDefault(name) + 1;
                }
            }

            kept += await Copy(connection, batch, claims.Select(c => c.Record).OfType<CheckedRecord>(), cancellationToken);
        }

        if (delivered != delivery.Records)
        {
            throw ProblemException.Conflict($"The delivery should have {delivery.Records} records but has {delivered}.");
        }

        // Nobody has counted the new rows yet, and the comparisons need a good plan.
        await connection.ExecuteLong("analyze catalog.batch_record", cancellationToken);
        var outside = (await connection.QueryLong("""
            select count(*)::int from catalog.batch_record r join catalog.batch b on b.id = r.batch_id
            where b.id = $1 and not st_covers(b.area,
              st_setsrid(st_makepoint((r.claims #>> '{position,lon}')::float8, (r.claims #>> '{position,lat}')::float8), 4326))
            """, row => row.GetInt32(0), cancellationToken, batch))[0];

        List<Finding> findings = [];
        void Find(string code, string severity, int count, string? detail)
        {
            if (count > 0)
            {
                findings.Add(new(code, severity, count, detail));
            }
        }

        Find("empty", BatchComparison.Blocking, kept == 0 ? 1 : 0, "No usable record. Published, it would claim that there is nothing in the area.");
        Find("invalid_record", BatchComparison.Warning, delivered - kept, "Without a valid name or position.");
        Find("invalid_value", BatchComparison.Warning, discarded.Values.Sum(), Examples(discarded));
        Find("outside_area", BatchComparison.Warning, outside, null);
        Find("unknown_category", BatchComparison.Info, unknown.Values.Sum(), Examples(unknown));
        var all = await BatchComparison.Compare(connection, batch, findings, cancellationToken);

        await connection.Execute(
            "update catalog.batch set record_count = $2, status = $3, findings = $4::jsonb where id = $1", cancellationToken,
            batch, kept, BatchComparison.IsBlocked(all) ? "blocked" : "checked", JsonSerializer.Serialize(all, CatalogEngine.Json));
        await connection.ExecuteLong("delete from intake.record where batch_id = $1", cancellationToken, intake);
        await connection.Execute("delete from intake.batch where id = $1", cancellationToken, intake);
        await transaction.CommitAsync(CancellationToken.None);
        return batch;
    }

    /// <summary>The most frequent ones with their number.</summary>
    private static string Examples(Dictionary<string, int> counts) =>
        string.Join(", ", counts.OrderByDescending(c => c.Value).ThenBy(c => c.Key, StringComparer.Ordinal).Take(MaxExamples)
            .Select(c => $"{(c.Key.Length > 0 ? c.Key : "(none)")} {c.Value}")) + (counts.Count > MaxExamples ? ", …" : "");

    private static async Task<int> Copy(NpgsqlConnection connection, long batch, IEnumerable<CheckedRecord> records, CancellationToken cancellationToken)
    {
        await using var writer = await connection.BeginBinaryImportAsync(
            "copy catalog.batch_record (batch_id, external_id, claims, confidence, content_hash) from stdin (format binary)", cancellationToken);
        writer.Timeout = TimeSpan.Zero;
        foreach (var record in records)
        {
            await writer.StartRowAsync(cancellationToken);
            await writer.WriteAsync(batch, NpgsqlDbType.Bigint, cancellationToken);
            await writer.WriteAsync(record.ExternalId, NpgsqlDbType.Text, cancellationToken);
            await writer.WriteAsync(record.Claims, NpgsqlDbType.Jsonb, cancellationToken);
            if (record.Confidence is { } confidence)
            {
                await writer.WriteAsync(confidence, NpgsqlDbType.Real, cancellationToken);
            }
            else
            {
                await writer.WriteNullAsync(cancellationToken);
            }

            await writer.WriteAsync(record.Hash, NpgsqlDbType.Bytea, cancellationToken);
        }

        return (int)await writer.CompleteAsync(cancellationToken);
    }
}
