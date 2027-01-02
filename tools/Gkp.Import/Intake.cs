using System.Text.Json;
using System.Text.Json.Serialization;
using Npgsql;
using NpgsqlTypes;

namespace Gkp.Import;

/// <param name="Job">What the service asked for, done with this delivery.</param>
internal sealed record Delivery(string Source, string Release, string Region, Area Area, DateTimeOffset RetrievedAt, long? Job = null);

internal static class Intake
{
    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>
    /// Delivers all records in one transaction, or nothing: an import tool may not delete, so whatever an aborted
    /// run left behind would stay.
    /// </summary>
    /// <param name="report">What was left out. Asked once all records are read.</param>
    internal static async Task<(long Batch, int Records)> DeliverAsync(
        string connectionString, Delivery delivery, IEnumerable<SourceRecord> records, Func<IEnumerable<string>>? report = null)
    {
        // Once the last record has arrived, the database checks every one of them before it answers. For a country
        // that takes longer than the 30 seconds a command has by default.
        var patient = new NpgsqlConnectionStringBuilder(connectionString) { CommandTimeout = (int)TimeSpan.FromMinutes(30).TotalSeconds };
        await using var connection = new NpgsqlConnection(patient.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await using var open = new NpgsqlCommand(
            """
            insert into intake.batch (source_key, release, region, area, tool, retrieved_at)
            values ($1, $2, $3, st_geomfromtext($4, 4326), $5, $6)
            returning id
            """,
            connection)
        {
            Parameters =
            {
                new() { Value = delivery.Source },
                new() { Value = delivery.Release },
                new() { Value = delivery.Region },
                new() { Value = delivery.Area.WellKnownText },
                new() { Value = $"Gkp.Import {typeof(Intake).Assembly.GetName().Version!.ToString(3)}" },
                new() { Value = delivery.RetrievedAt },
            },
        };
        var batch = (long)(await open.ExecuteScalarAsync())!;

        var count = 0;
        await using (var copy = await connection.BeginBinaryImportAsync(
            "copy intake.record (batch_id, external_id, claims, confidence) from stdin (format binary)"))
        {
            foreach (var record in records)
            {
                await copy.StartRowAsync();
                await copy.WriteAsync(batch, NpgsqlDbType.Bigint);
                await copy.WriteAsync(record.ExternalId, NpgsqlDbType.Text);
                await copy.WriteAsync(JsonSerializer.Serialize(record.Claims, Json), NpgsqlDbType.Jsonb);
                if (record.Confidence is { } confidence)
                {
                    await copy.WriteAsync((float)confidence, NpgsqlDbType.Real);
                }
                else
                {
                    await copy.WriteNullAsync();
                }

                count++;
            }

            if (count == 0)
            {
                throw new InvalidDataException("The source has no records in this area. An empty delivery would claim that nothing is there.");
            }

            await copy.CompleteAsync();
        }

        await using var complete = new NpgsqlCommand("update intake.batch set completed_at = now(), record_count = $2, report = $3 where id = $1", connection)
        {
            Parameters = { new() { Value = batch }, new() { Value = count }, new() { Value = report?.Invoke().ToArray() ?? [] } },
        };
        await complete.ExecuteNonQueryAsync();
        if (delivery.Job is { } job)
        {
            await using var finish = new NpgsqlCommand("update intake.job set finished_at = now(), delivery = $2 where id = $1 and finished_at is null", connection)
            {
                Parameters = { new() { Value = job }, new() { Value = batch } },
            };
            if (await finish.ExecuteNonQueryAsync() == 0)
            {
                throw new InvalidOperationException("The service does not ask for this delivery any more.");
            }
        }

        await transaction.CommitAsync();
        return (batch, count);
    }

    /// <summary>Fails before a long download when the delivery could not be made anyway.</summary>
    internal static async Task CheckAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("select from intake.batch limit 0", connection);
        await command.ExecuteNonQueryAsync();
    }
}
