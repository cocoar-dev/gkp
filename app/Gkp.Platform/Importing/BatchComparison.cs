using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Npgsql;

namespace Gkp.Platform.Importing;

/// <summary>What speaks against a batch in view of the last published one of its source and region.</summary>
internal static class BatchComparison
{
    public const string Blocking = "blocking";
    public const string Warning = "warning";
    public const string Info = "info";

    /// <summary>With more records missing, the delivery is more likely broken than the world.</summary>
    private const double MaxMissing = 0.1;

    private static readonly string[] Codes = ["older_release", "smaller_area", "many_missing", "some_missing"];

    /// <summary>The findings of the batch, with those of an earlier comparison replaced.</summary>
    public static async Task<IReadOnlyList<Finding>> Compare(
        NpgsqlConnection connection, long batch, IReadOnlyList<Finding> findings, CancellationToken cancellationToken) =>
        [.. await Compare(connection, batch, cancellationToken), .. findings.Where(f => !Codes.Contains(f.Code))];

    public static bool IsBlocked(IReadOnlyList<Finding> findings) => findings.Any(f => f.Severity == Blocking);

    private static async Task<IReadOnlyList<Finding>> Compare(NpgsqlConnection connection, long batch, CancellationToken cancellationToken)
    {
        var last = (await connection.QueryLong("""
            select last.release, b.release, last.retrieved_at > b.retrieved_at, st_covers(b.area, last.area),
              (select count(*)::int from catalog.batch_record where batch_id = last.batch_id),
              (select count(*)::int from catalog.batch_record o where o.batch_id = last.batch_id
                and not exists (select from catalog.batch_record n where n.batch_id = b.id and n.external_id = o.external_id))
            from catalog.batch b join catalog.coverage last on last.source_key = b.source_key and last.region = b.region and last.batch_id <> b.id
            where b.id = $1
            """, row => (
                Release: row.GetString(0), Own: row.GetString(1), Later: row.GetBoolean(2), Covered: row.GetBoolean(3),
                Records: row.GetInt32(4), Missing: row.GetInt32(5)), cancellationToken, batch)).SingleOrDefault();
        var findings = new List<Finding>();
        if (last.Release is null)
        {
            return findings;
        }

        if (ReleaseOrder.Compare(last.Own, last.Release) is var order && (order < 0 || (order == 0 && last.Later)))
        {
            findings.Add(new("older_release", Blocking, 1, $"Release {last.Release} is published, and this is an older delivery."));
        }

        if (!last.Covered)
        {
            findings.Add(new("smaller_area", Blocking, 1, "The area does not contain the one of the published delivery."));
        }

        if (last.Missing > 0)
        {
            var many = last.Missing > MaxMissing * last.Records;
            findings.Add(new(
                many ? "many_missing" : "some_missing", many ? Blocking : Info, last.Missing,
                FormattableString.Invariant($"{100.0 * last.Missing / last.Records:0.#} % of the {last.Records} records of release {last.Release}.")));
        }

        return findings;
    }
}
