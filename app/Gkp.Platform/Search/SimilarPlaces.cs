using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;

namespace Gkp.Platform.Search;

/// <summary>Places that may be the described one, so that nobody enters a place twice.</summary>
public sealed class SimilarPlaces(CatalogReader catalog, CatalogEngine engine, Reference reference)
{
    /// <summary>The engine never proposes a place further away.</summary>
    private const int Radius = 1_000;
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
            CategoryGroup = question.Category is null ? null : reference.Find(question.Category)?.Group,
            Street = question.Address?.Street,
            Locality = question.Address?.Locality,
            Website = question.Website,
            Phone = question.Phone,
        };
        var key = engine.Keys(name).FirstOrDefault() ?? "";
        return catalog.Read(async snapshot =>
        {
            var rows = await snapshot.Connection.Query($"""
                select {PlaceReader.SummaryColumns}, st_distance(p.position, here.point),
                  p.facts -> 'website' ->> 'value', p.facts -> 'phone' ->> 'value', p.facts -> 'aliases' -> 'value'
                from (select st_setsrid(st_makepoint($1, $2), 4326)::geography as point) here
                join catalog.place p on st_dwithin(p.position, here.point, $3)
                where p.merged_into is null and not p.withdrawn
                order by word_similarity($4, p.search_text) >= 0.3 desc, p.position <-> here.point
                limit $5
                """, row => (
                    Place: PlaceReader.Summary(row) with { Metres = Math.Round(row.GetDouble(9), 1) },
                    Website: row.Optional<string>(10), Phone: row.Optional<string>(11), Aliases: row.IsDBNull(12) ? [] : row.GetFieldValue<JsonElement>(12).Deserialize<string[]>()!),
                cancellationToken, question.Position.Lon, question.Position.Lat, (double)Radius, key, MaxCandidates);

            var candidates = rows.ToDictionary(r => r.Place.Id.ToString());
            var decision = engine.Match([new(record, [.. rows.Select(r => new MatchCandidate
            {
                Id = r.Place.Id.ToString(),
                Name = r.Place.Name,
                Aliases = r.Aliases,
                Position = new(r.Place.Position.Lat, r.Place.Position.Lon),
                Category = r.Place.Category,
                CategoryGroup = reference.Find(r.Place.Category)?.Group,
                Street = r.Place.Address?.Street,
                Locality = r.Place.Address?.Locality,
                Website = r.Website,
                Phone = r.Phone,
            })])])[0];
            return (IReadOnlyList<SimilarPlace>)[.. decision.Evidence.Select(e => new SimilarPlace(
                candidates[e.Id].Place, new(e.Verdict == MatchOutcome.Same ? "same" : "uncertain", e.Metres, e.Name, e.Reasons)))];
        }, cancellationToken);
    }
}
