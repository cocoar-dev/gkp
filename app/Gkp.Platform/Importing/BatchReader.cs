using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;

namespace Gkp.Platform.Importing;

/// <summary>What import tools delivered and what became of it.</summary>
public sealed class BatchReader(CatalogReader catalog)
{
    public Task<List<IntakeInfo>> Intake(CancellationToken cancellationToken) => catalog.Read(s => s.Connection.Query("""
        select id, source_key, release, region, tool, retrieved_at, completed_at is not null, record_count
        from intake.batch order by id desc
        """, row => new IntakeInfo(
            row.GetInt64(0), row.GetString(1), row.GetString(2), row.GetString(3), row.GetString(4), row.GetFieldValue<DateTimeOffset>(5),
            row.GetBoolean(6), row.IsDBNull(7) ? null : row.GetInt32(7)), s.CancellationToken), cancellationToken);

    public Task<List<BatchInfo>> All(CancellationToken cancellationToken) => Read(null, cancellationToken);

    public async Task<BatchInfo> One(long id, CancellationToken cancellationToken) =>
        (await Read(id, cancellationToken)).SingleOrDefault() ?? throw Unknown(id);

    internal static ProblemException Unknown(long id) => ProblemException.NotFound($"There is no batch {id}.");

    private Task<List<BatchInfo>> Read(long? id, CancellationToken cancellationToken) => catalog.Read(s => s.Connection.Query("""
        select id, source_key, release, region, retrieved_at, sealed_at, sealed_by, record_count, status, findings, result,
          decided_by, published_revision, failure
        from catalog.batch where id = $1 or $1 is null order by id desc
        """, row => new BatchInfo(
            row.GetInt64(0), row.GetString(1), row.GetString(2), row.GetString(3),
            row.GetFieldValue<DateTimeOffset>(4), row.GetFieldValue<DateTimeOffset>(5), row.GetString(6), row.GetInt32(7),
            Enum.Parse<BatchStatus>(row.GetString(8), ignoreCase: true),
            row.GetFieldValue<JsonElement>(9).Deserialize<Finding[]>(CatalogEngine.Json)!,
            row.IsDBNull(10) ? null : row.GetFieldValue<JsonElement>(10).Deserialize<BatchResult>(CatalogEngine.Json),
            row.Optional<string>(11), row.IsDBNull(12) ? null : row.GetInt64(12), row.Optional<string>(13)),
        s.CancellationToken, new Npgsql.NpgsqlParameter { Value = id ?? (object)DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bigint }), cancellationToken);
}
