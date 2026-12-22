using System.Globalization;
using Gkp.Engine;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Npgsql;

namespace Gkp.Platform.Search;

/// <param name="Near">Orders by distance and, together with <paramref name="Radius"/>, limits the area.</param>
/// <param name="Box">West, south, east and north in degrees.</param>
public sealed record SearchQuestion(
    string? Text, string? Category, Position? Near, double? Radius, (double West, double South, double East, double North)? Box, int Limit, bool IncludeClosed);

/// <summary>Selects candidates with the indexes of the database. Their order is up to the engine.</summary>
public sealed class PlaceSearch(CatalogReader catalog, CatalogEngine engine, Reference reference)
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;
    private const int MaxCandidates = 300;

    /// <summary>Candidates whose name and address share the text. The name has to match as well, so they are few.</summary>
    private const int MaxAddressed = 100;

    private const int MaxTextLength = 200;
    private const double MaxRadius = 100_000;

    // Low enough for a typing error in a single word: `stefansdom` and `stephansdom` share 0.53.
    private const double Similar = 0.4;

    /// <summary>Up to this length a text has too few letters to be similar to anything, so it has to start a word.</summary>
    private const int Prefix = 2;

    public static SearchQuestion Question(
        string? q, string? category, double? lat, double? lon, double? radius, string? bbox, int? limit, bool? includeClosed)
    {
        if (lat.HasValue != lon.HasValue || (radius.HasValue && !lat.HasValue))
        {
            throw ProblemException.Invalid("A point needs both 'lat' and 'lon', and 'radius' needs a point.");
        }

        Position? near = lat.HasValue ? new Position(lat.Value, lon!.Value) : null;
        if (near is { } point)
        {
            Attributes.CheckPosition(point);
        }

        if (radius is not (null or > 0 and <= MaxRadius))
        {
            throw ProblemException.Invalid($"'radius' must be more than 0 and at most {MaxRadius} metres.");
        }

        if (limit < 1)
        {
            throw ProblemException.Invalid("'limit' must be at least 1.");
        }

        if (q?.Length > MaxTextLength)
        {
            throw ProblemException.Invalid($"'q' has at most {MaxTextLength} characters.");
        }

        return new(q, category, near, radius, Box(bbox), Math.Min(limit ?? DefaultLimit, MaxLimit), includeClosed ?? false);
    }

    public Task<SearchAnswer> Search(SearchQuestion question, CancellationToken cancellationToken)
    {
        var asked = engine.Query(question.Text ?? "", Similar);
        string[] keys = [.. asked.Names.Select(n => n.Text)];
        if (keys.Length == 0 && question is { Radius: null, Box: null })
        {
            throw ProblemException.Invalid("A search needs a text or an area: 'q', 'bbox', or 'lat', 'lon' and 'radius'.");
        }

        var categories = string.IsNullOrWhiteSpace(question.Category) ? null : reference.Expand(question.Category);
        return catalog.Read(async snapshot =>
        {
            var (candidates, capped) = await Candidates(snapshot, question, asked, keys, categories);
            var ranked = engine.Rank(new(
                keys, [.. candidates.Values.Select(c => new RankCandidate(c.Place.Id.ToString(), c.Keys, c.Place.Name, c.Address, c.Named, c.Prominence, c.Place.Metres))], MaxCandidates));
            // Candidates of a text come with the most similar first. Once some of them are not relevant, none is missing.
            var truncated = ranked.Count > question.Limit || (capped && ranked.Count == candidates.Count);
            return new SearchAnswer(
                snapshot.Revision, await Coverage(snapshot, question), truncated,
                [.. ranked.Take(question.Limit).Select(r => candidates[Guid.Parse(r.Id)].Place)]);
        }, cancellationToken);
    }

    private async Task<(Dictionary<Guid, Candidate> Candidates, bool Capped)> Candidates(
        CatalogSnapshot snapshot, SearchQuestion question, TextQuery asked, string[] keys, string[]? categories)
    {
        await using var command = snapshot.Connection.Command("");
        string Parameter(object value)
        {
            command.Parameters.Add(new() { Value = value });
            return $"${command.Parameters.Count}";
        }

        var conditions = new List<string> { "p.merged_into is null", "not p.withdrawn" };
        if (!question.IncludeClosed)
        {
            conditions.Add("p.operating_status <> 'permanently_closed'");
        }

        var point = question.Near is { } near
            ? $"st_setsrid(st_makepoint({Parameter(near.Lon)}, {Parameter(near.Lat)}), 4326)::geography"
            : null;
        // The planner does not know that comparing a text takes longer than reading a row. With the index of the area it would
        // compare the names of a whole city, so with a text long enough for its own index the area has none.
        var byText = keys.Length > 0 && keys.All(k => k.Length > Prefix);
        if (question.Radius is { } radius)
        {
            conditions.Add(byText ? $"st_distance(p.position, {point}) <= {Parameter(radius)}" : $"st_dwithin(p.position, {point}, {Parameter(radius)})");
        }

        if (question.Box is { } box)
        {
            conditions.Add(byText
                ? $"st_x(p.position::geometry) between {Parameter(box.West)} and {Parameter(box.East)} and st_y(p.position::geometry) between {Parameter(box.South)} and {Parameter(box.North)}"
                : $"p.position::geometry && {Envelope(box, Parameter)}");
        }

        if (categories is not null || keys.Length == 0)
        {
            conditions.Add($"p.category = any({Parameter(categories ?? [.. reference.Relevant])})");
        }

        var distance = point is null ? "null::float8" : $"st_distance(p.position, {point})";
        var columns = $"{PlaceReader.SummaryColumns}, p.search_keys, p.prominence, {distance}, catalog.address_text(p.facts)";
        string Select(string order, int limit, string? condition = null) => $"""
            (select {columns}, {limit} from catalog.place p
             where {string.Join(" and ", condition is null ? conditions : conditions.Append(condition))} order by {order} limit {limit})
            """;

        string[] named = [];
        if (keys.Length == 0)
        {
            // Both the nearest and the most prominent places can end up in front.
            var limit = point is null ? MaxCandidates : MaxCandidates / 2;
            command.CommandText = point is null
                ? Select("p.prominence desc, p.id", limit)
                : $"{Select($"p.position <-> {point}", limit)} union all {Select("p.prominence desc, p.id", limit)}";
        }
        else
        {
            named = reference.Named(keys);
            var matches = asked.Names.Select(n => n.Text.Length > Prefix
                ? $"{Parameter(n.Lookup)} <% p.search_text"
                : $"p.search_text like {Parameter(n.Text)} || '%' or p.search_text like '% ' || {Parameter(n.Text)} || '%'");
            var similarity = string.Join(", ", asked.Names.Select(n => $"word_similarity({Parameter(n.Text)}, p.search_text)"));
            var isNamed = $"p.category = any({Parameter(named)})";
            var tie = $"{(point is null ? "p.prominence desc" : $"p.position <-> {point}")}, p.id";
            var byName = Select($"""
                p.search_keys && {Parameter(keys)} desc, case when {isNamed} then 1 else greatest({similarity}) end desc, {tie}
                """, MaxCandidates, $"({string.Join(" or ", named.Length > 0 ? matches.Append(isNamed) : matches)})");
            // `Example Books High Street`: the name of some places has too little of it to be among the most similar.
            var splits = asked.Splits.Select(s => (Asked: s, Name: Parameter(s.Name.Text), Address: Parameter(s.Address.Text))).ToArray();
            var pairs = splits.Select(s =>
            {
                var name = s.Asked.Name.Text.Length <= Prefix ? $"p.search_text ~ ('\\m' || {s.Name} || '\\M')" : $"{Parameter(s.Asked.Name.Lookup)} <% p.search_text";
                return $"({name} and {Parameter(s.Asked.Address.Lookup)} <% catalog.address_text(p.facts))";
            });
            command.CommandText = splits.Length == 0 ? byName : $"""
                {byName} union all {Select(
                    $"greatest({string.Join(", ", splits.Select(s => $"word_similarity({s.Name}, p.search_text) + word_similarity({s.Address}, catalog.address_text(p.facts))"))}) desc, {tie}",
                    MaxAddressed,
                    $"({string.Join(" or ", pairs)})")}
                """;
        }

        await snapshot.Connection.Execute(
            "select set_config('pg_trgm.word_similarity_threshold', $1, true)", snapshot.CancellationToken, Similar.ToString(CultureInfo.InvariantCulture));
        var candidates = new Dictionary<Guid, Candidate>();
        var rows = new Dictionary<int, int>();
        await using var reader = await command.ExecuteReaderAsync(snapshot.CancellationToken);
        while (await reader.ReadAsync(snapshot.CancellationToken))
        {
            var limit = reader.GetInt32(PlaceReader.Columns + 4);
            rows[limit] = rows.GetValueOrDefault(limit) + 1;
            var place = PlaceReader.Summary(reader);
            candidates.TryAdd(place.Id, new(
                place with { Metres = reader.IsDBNull(PlaceReader.Columns + 2) ? null : Math.Round(reader.GetDouble(PlaceReader.Columns + 2), 1) },
                reader.GetFieldValue<string[]>(PlaceReader.Columns), reader.GetString(PlaceReader.Columns + 3), named.Contains(place.Category),
                reader.GetFloat(PlaceReader.Columns + 1)));
        }

        return (candidates, rows.Any(r => r.Value >= r.Key));
    }

    private static async Task<Coverage> Coverage(CatalogSnapshot snapshot, SearchQuestion question)
    {
        await using var command = snapshot.Connection.Command("");
        string Parameter(object value)
        {
            command.Parameters.Add(new() { Value = value });
            return $"${command.Parameters.Count}";
        }

        var areas = new List<string>();
        if (question.Box is { } box)
        {
            areas.Add(Envelope(box, Parameter));
        }

        if (question is { Near: { } near, Radius: { } radius })
        {
            areas.Add($"st_buffer(st_setsrid(st_makepoint({Parameter(near.Lon)}, {Parameter(near.Lat)}), 4326)::geography, {Parameter(radius)})::geometry");
        }

        if (areas.Count == 0)
        {
            return Api.Coverage.Unknown;
        }

        var area = areas.Count == 1 ? areas[0] : $"st_intersection({areas[0]}, {areas[1]})";
        command.CommandText = $"""
            select case when st_covers(st_union(c.area), a.area) then 'covered' when st_intersects(st_union(c.area), a.area) then 'partly' end
            from (select {area} as area) a left join catalog.coverage c on not c.supplements and st_intersects(c.area, a.area)
            group by a.area
            """;
        return await command.ExecuteScalarAsync(snapshot.CancellationToken) switch
        {
            "covered" => Api.Coverage.Covered,
            "partly" => Api.Coverage.Partly,
            _ => Api.Coverage.None,
        };
    }

    private static string Envelope((double West, double South, double East, double North) box, Func<object, string> parameter) =>
        $"st_makeenvelope({parameter(box.West)}, {parameter(box.South)}, {parameter(box.East)}, {parameter(box.North)}, 4326)";

    private static (double, double, double, double)? Box(string? bbox)
    {
        if (string.IsNullOrWhiteSpace(bbox))
        {
            return null;
        }

        var parts = bbox.Split(',').Select(p => double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : double.NaN).ToArray();
        return parts is [>= -180 and var west, >= -90 and var south, <= 180 and var east, <= 90 and var north] && west < east && south < north
            ? (west, south, east, north)
            : throw ProblemException.Invalid("'bbox' must be west,south,east,north in degrees, such as 16.3,48.1,16.5,48.3.");
    }

    private sealed record Candidate(PlaceSummary Place, string[] Keys, string Address, bool Named, double Prominence);
}
