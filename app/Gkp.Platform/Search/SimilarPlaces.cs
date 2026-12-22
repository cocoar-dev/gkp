using Gkp.Engine;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;

namespace Gkp.Platform.Search;

/// <summary>Places that may be the described one, so that nobody enters a place twice.</summary>
public sealed class SimilarPlaces(CatalogReader catalog, CatalogEngine engine, Reference reference)
{
    private const int MaxCandidates = 200;

    public Task<IReadOnlyList<SimilarPlace>> Find(SimilarQuestion question, CancellationToken cancellationToken)
    {
        var name = Attributes.Text(Attributes.Name, question.Name, 200);
        Attributes.CheckPosition(question.Position);
        var record = new PlaceDescription
        {
            Name = name,
            Position = new(question.Position.Lat, question.Position.Lon),
            Category = question.Category,
            CategoryGroup = reference.Kind(question.Category),
            Spacious = reference.IsSpacious(question.Category),
            Area = reference.IsArea(question.Category),
            Street = question.Address?.Street,
            Locality = question.Address?.Locality,
            Website = question.Website,
            Phone = question.Phone,
        };
        var key = engine.Keys(name).FirstOrDefault() ?? "";
        return catalog.Read(async snapshot =>
        {
            var rows = await snapshot.Connection.Query($"""
                select {PlaceReader.SummaryColumns}, st_distance(p.position, here.point), {PlaceDescriptions.OfFacts}
                from (select st_setsrid(st_makepoint($1, $2), 4326)::geography as point) here
                join catalog.place p on st_dwithin(p.position, here.point, $3)
                where p.merged_into is null and not p.withdrawn
                order by word_similarity($4, p.search_text) >= 0.3 desc, p.position <-> here.point
                limit $5
                """, row => (
                    Place: PlaceReader.Summary(row) with { Metres = Math.Round(row.GetDouble(PlaceReader.Columns), 1) },
                    Description: PlaceDescriptions.Read(row, PlaceReader.Columns + 1, reference, row.GetGuid(0).ToString())),
                snapshot.CancellationToken, question.Position.Lon, question.Position.Lat, (double)AreaMatchRequest.MaxMetres, key, MaxCandidates);

            var candidates = rows.ToDictionary(r => r.Place.Id.ToString());
            var decision = engine.Match([new(record, [.. rows.Select(r => r.Description)])])[0];
            return (IReadOnlyList<SimilarPlace>)[.. decision.Evidence.Select(e => new SimilarPlace(
                candidates[e.Id].Place, new(e.Verdict == MatchOutcome.Same ? "same" : "uncertain", e.Metres, e.Name, e.Reasons)))];
        }, cancellationToken);
    }
}
