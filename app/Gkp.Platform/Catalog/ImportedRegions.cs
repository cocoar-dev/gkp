using Gkp.Platform.Api;
using Gkp.Platform.Hosting;
using Gkp.Platform.Importing;

namespace Gkp.Platform.Catalog;

/// <summary>What was imported where.</summary>
internal static class ImportedRegions
{
    /// <summary>Days. An import can wait for its turn or for somebody.</summary>
    private const int Grace = 14;

    /// <param name="supplements">Also sources that only add to places of others. Without them it is where the catalog knows places: elsewhere an empty search proves nothing.</param>
    public static Task<List<CoverageInfo>> Regions(this CatalogSnapshot snapshot, bool supplements) =>
        snapshot.Connection.Query("""
            select source_key, region, release, record_count, retrieved_at, st_xmin(area), st_ymin(area), st_xmax(area), st_ymax(area)
            from catalog.coverage where $1 or not supplements order by source_key, region
            """, row => new CoverageInfo(
                row.GetString(0), row.GetString(1), row.GetString(2), row.GetInt32(3), row.GetFieldValue<DateTimeOffset>(4),
                [row.GetDouble(5), row.GetDouble(6), row.GetDouble(7), row.GetDouble(8)]), snapshot.CancellationToken, supplements);

    /// <summary>How old the data of each region are, also those of sources that only add to others.</summary>
    /// <param name="maxDays">
    /// Beyond this age they should be imported again, unless the same source brought a newer region around it. A source that the
    /// schedule fetches less often has two weeks more than that.
    /// </param>
    public static async Task<List<SourceAge>> Ages(this CatalogSnapshot snapshot, TimeProvider clock, int maxDays, ImportSettings imports)
    {
        var schedules = await SourceSchedule.Read(snapshot.Connection, imports, snapshot.CancellationToken);
        return await snapshot.Connection.Query("""
            select c.source_key, s.name, c.region, c.release, c.retrieved_at, exists (
                select from catalog.coverage o where o.source_key = c.source_key and o.region <> c.region and o.retrieved_at > c.retrieved_at
                  and st_covers(o.area, c.area))
            from catalog.coverage c join catalog.source s on s.key = c.source_key order by c.source_key, c.region
            """, row =>
            {
                var retrieved = row.GetFieldValue<DateTimeOffset>(4);
                var age = clock.DaysSince(retrieved);
                return new SourceAge(row.GetString(0), row.GetString(1), row.GetString(2), row.GetString(3), retrieved, age,
                    !row.GetBoolean(5) && age > Math.Max(maxDays, (schedules.GetValueOrDefault(row.GetString(0))?.Interval?.Days ?? 0) + Grace));
            }, snapshot.CancellationToken);
    }

    /// <summary>How old data are that were retrieved at that time.</summary>
    public static int DaysSince(this TimeProvider clock, DateTimeOffset retrieved) => (int)(clock.GetUtcNow() - retrieved).TotalDays;
}
