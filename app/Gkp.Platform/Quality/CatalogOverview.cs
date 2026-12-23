using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;

namespace Gkp.Platform.Quality;

/// <summary>What there is in the catalog. It counts every place, so the answer is kept until the catalog changes.</summary>
public sealed class CatalogOverview(CatalogReader catalog)
{
    /// <summary>Pixels. Smaller pictures are often scans of old prints.</summary>
    private const int LeastWidth = 900;

    /// <summary>Whose picture can stand for a category. It spares reading the facts of all the others.</summary>
    private const double LeastProminence = 0.5;

    private OverviewAnswer? _last;

    public Task<OverviewAnswer> Read(CancellationToken cancellationToken) => catalog.Read(async snapshot =>
    {
        if (_last is { } last && last.Revision == snapshot.Revision)
        {
            return last;
        }

        // Counted apart from the pictures: with one question for both, the database reads the places in the order of their categories, one by one.
        var categories = await snapshot.Connection.Query("""
            with kind as (
              select category, count(*)::int as places from catalog.place
              where merged_into is null and not withdrawn and operating_status <> 'permanently_closed'
              group by category)
            select kind.category, kind.places, best.picture
            from kind left join lateral (
              select facts #> '{image,value}' as picture from catalog.place
              where category = kind.category and merged_into is null and not withdrawn and operating_status <> 'permanently_closed'
                and prominence >= $1 and (facts #>> '{image,value,width}')::int >= $2
              order by prominence desc, id limit 1) best on true
            order by 2 desc, 1
            """, row => new CategoryOverview(
                row.GetString(0), row.GetInt32(1), row.IsDBNull(2) ? null : row.GetFieldValue<JsonElement>(2).Deserialize<Image>(CatalogEngine.Json)),
            snapshot.CancellationToken, LeastProminence, LeastWidth);
        return _last = new(snapshot.Revision, categories.Sum(c => c.Count), categories);
    }, cancellationToken);
}
