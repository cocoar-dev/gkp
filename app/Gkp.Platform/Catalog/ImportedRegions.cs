using Gkp.Platform.Api;

namespace Gkp.Platform.Catalog;

/// <summary>What was imported where.</summary>
internal static class ImportedRegions
{
    /// <param name="supplements">Also sources that only add to places of others. Without them it is where the catalog knows places: elsewhere an empty search proves nothing.</param>
    public static Task<List<CoverageInfo>> Regions(this CatalogSnapshot snapshot, bool supplements) =>
        snapshot.Connection.Query("""
            select source_key, region, release, record_count, retrieved_at, st_xmin(area), st_ymin(area), st_xmax(area), st_ymax(area)
            from catalog.coverage where $1 or not supplements order by source_key, region
            """, row => new CoverageInfo(
                row.GetString(0), row.GetString(1), row.GetString(2), row.GetInt32(3), row.GetFieldValue<DateTimeOffset>(4),
                [row.GetDouble(5), row.GetDouble(6), row.GetDouble(7), row.GetDouble(8)]), snapshot.CancellationToken, supplements);

    /// <summary>How old the data of each region are, also those of sources that only add to others.</summary>
    /// <param name="maxDays">Beyond this age they should be imported again.</param>
    public static Task<List<SourceAge>> Ages(this CatalogSnapshot snapshot, TimeProvider clock, int maxDays) =>
        snapshot.Connection.Query("""
            select c.source_key, s.name, c.region, c.release, c.retrieved_at
            from catalog.coverage c join catalog.source s on s.key = c.source_key order by c.source_key, c.region
            """, row =>
            {
                var retrieved = row.GetFieldValue<DateTimeOffset>(4);
                var age = clock.DaysSince(retrieved);
                return new SourceAge(row.GetString(0), row.GetString(1), row.GetString(2), row.GetString(3), retrieved, age, age > maxDays);
            }, snapshot.CancellationToken);

    /// <summary>How old data are that were retrieved at that time.</summary>
    public static int DaysSince(this TimeProvider clock, DateTimeOffset retrieved) => (int)(clock.GetUtcNow() - retrieved).TotalDays;
}
