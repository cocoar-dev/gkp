using Gkp.Platform.Api;

namespace Gkp.Platform.Catalog;

/// <summary>Where the catalog knows places from a source. Elsewhere an empty search proves nothing.</summary>
internal static class ImportedRegions
{
    public static Task<List<CoverageInfo>> Regions(this CatalogSnapshot snapshot, CancellationToken cancellationToken) =>
        snapshot.Connection.Query("""
            select source_key, region, release, record_count, retrieved_at, st_xmin(area), st_ymin(area), st_xmax(area), st_ymax(area)
            from catalog.coverage order by source_key, region
            """, row => new CoverageInfo(
                row.GetString(0), row.GetString(1), row.GetString(2), row.GetInt32(3), row.GetFieldValue<DateTimeOffset>(4),
                [row.GetDouble(5), row.GetDouble(6), row.GetDouble(7), row.GetDouble(8)]), cancellationToken);
}
