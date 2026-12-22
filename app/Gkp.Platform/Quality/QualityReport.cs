using Gkp.Platform.Api;
using Gkp.Platform.Catalog;

namespace Gkp.Platform.Quality;

/// <summary>How complete the catalog is and how old its data are. Counts active places unless it says otherwise.</summary>
public sealed class QualityReport(CatalogReader catalog)
{
    private const string Active = "merged_into is null and not withdrawn";

    public Task<QualityAnswer> Read(CancellationToken cancellationToken) => catalog.Read(async snapshot =>
    {
        var totals = (await snapshot.Connection.Query($"""
            select count(*) filter (where {Active})::int,
              count(*) filter (where {Active} and curated)::int,
              count(*) filter (where merged_into is null and withdrawn)::int,
              count(*) filter (where merged_into is not null)::int,
              count(*) filter (where {Active} and conflicts <> '{"{}"}')::int,
              (select count(*) from catalog.review where decision is null)::int
            from catalog.place
            """, row => Enumerable.Range(0, 6).Select(row.GetInt32).ToArray(), cancellationToken))[0];

        Task<List<CountItem>> Count(string key, string from = "catalog.place") => snapshot.Connection.Query(
            $"select {key} as key, count(*)::int from {from} where {Active} group by 1 order by 2 desc, 1",
            row => new CountItem(row.GetString(0), row.GetInt32(1)), cancellationToken);

        return new QualityAnswer(
            snapshot.Revision, totals[0], totals[1], totals[2], totals[3], totals[4], totals[5],
            await Count("category"),
            await Count("operating_status"),
            await Count("attribute", "catalog.place, jsonb_object_keys(facts) attribute"),
            await snapshot.Regions(supplements: true, cancellationToken));
    }, cancellationToken);
}
