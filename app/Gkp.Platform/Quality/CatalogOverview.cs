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

        var categories = await snapshot.Connection.Query($$"""
            select category, count(*)::int, (array_agg(facts #> '{image,value}' order by prominence desc, id)
              filter (where case when prominence >= $1 then (facts #>> '{image,value,width}')::int >= $2 end))[1]
            from catalog.place
            where merged_into is null and not withdrawn and operating_status <> 'permanently_closed'
            group by category order by 2 desc, 1
            """, row => new CategoryOverview(
                row.GetString(0), row.GetInt32(1), row.IsDBNull(2) ? null : row.GetFieldValue<JsonElement>(2).Deserialize<Image>(CatalogEngine.Json)),
            snapshot.CancellationToken, LeastProminence, LeastWidth);
        return _last = new(snapshot.Revision, categories.Sum(c => c.Count), categories);
    }, cancellationToken);
}
