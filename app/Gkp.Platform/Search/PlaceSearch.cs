using System.Globalization;
using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Npgsql;
using Opening = Gkp.Platform.Api.Opening;

namespace Gkp.Platform.Search;

/// <param name="Category">Categories and groups, of which a place has one.</param>
/// <param name="Feature">Features, of which a place has at least one.</param>
/// <param name="Near">Orders by distance and, together with <paramref name="Radius"/>, limits the area.</param>
/// <param name="Box">West, south, east and north in degrees.</param>
/// <param name="At">When the hits say whether they are open.</param>
/// <param name="Opening">Only places in one of these states at that moment.</param>
public sealed record SearchQuestion(
    string? Text, string? Category, string? Feature, Position? Near, double? Radius, (double West, double South, double East, double North)? Box, int Limit,
    bool IncludeClosed, Moment? At, IReadOnlyList<string>? Opening)
{
    /// <summary>Places whose hours nobody knows are not wanted.</summary>
    public bool OnlyKnownHours => Opening?.Contains(PlaceSearch.UnknownState) == false;
}

/// <summary>Selects candidates with the indexes of the database. Their order is up to the engine.</summary>
public sealed class PlaceSearch(CatalogReader catalog, PlaceReader places, OpeningHours hours, CatalogEngine engine, Reference reference)
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;
    public const string UnknownState = "unknown";
    private const string ClosedState = "closed";
    private const int MaxCandidates = 300;

    /// <summary>How many times more candidates are read when most of them may drop out: at midnight few places are open.</summary>
    private const int MoreWithKnownHours = 3;

    /// <summary>Candidates whose name and address share the text. The name has to match as well, so they are few.</summary>
    private const int MaxAddressed = 100;

    /// <summary>Candidates at a landmark that the text names, and how many places of its name can be the one that is meant.</summary>
    private const int MaxAtLandmark = 100;
    private const int MaxLandmarks = 3;

    /// <summary>Candidates of a kind that the text asks for somewhere: the best known, the nearest, and those with the address.</summary>
    private const int MaxOfKind = 100;

    /// <summary>The order of a place <c>p</c> when nothing else decides. The engine puts doubtful places last as well.</summary>
    private const string BestKnown = "p.position_doubt is not null, p.prominence desc, p.id";

    private const int MaxTextLength = 200;
    private const double MaxRadius = 100_000;

    // Low enough for a typing error in a single word: `stefansdom` and `stephansdom` share 0.53.
    private const double Similar = 0.4;

    /// <summary>The same for a name at a landmark, compared with whole words only: `starbuks` and `starbucks` share 0.58.</summary>
    private const double SimilarWords = 0.5;

    /// <summary>Up to this length a text has too few letters to be similar to anything, so it has to start a word.</summary>
    private const int Prefix = 2;

    public static SearchQuestion Question(
        string? q, string? category, string? feature, double? lat, double? lon, double? radius, string? bbox, int? limit, bool? includeClosed,
        string? at, string? opening)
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

        var states = States(opening);
        return new(
            q, category, feature, near, radius, Box(bbox), Math.Min(limit ?? DefaultLimit, MaxLimit), includeClosed ?? false,
            Moment.Parse(at) ?? (states is null ? null : Moment.Now), states);
    }

    public Task<SearchAnswer> Search(SearchQuestion question, CancellationToken cancellationToken) =>
        Search(question, (_, answer) => Task.FromResult(answer), cancellationToken);

    /// <param name="complete">Reads what else belongs to the answer from the same state of the catalog.</param>
    public Task<T> Search<T>(SearchQuestion question, Func<CatalogSnapshot, SearchAnswer, Task<T>> complete, CancellationToken cancellationToken)
    {
        var asked = engine.Query(question.Text ?? "", Similar);
        string[] keys = [.. asked.Names.Select(n => n.Text)];
        if (keys.Length == 0 && question is { Radius: null, Box: null })
        {
            throw ProblemException.Invalid("A search needs a text in 'q' or an area, such as 'lat', 'lon' and 'radius'.");
        }

        var categories = string.IsNullOrWhiteSpace(question.Category) ? null : reference.Expand(question.Category);
        var features = string.IsNullOrWhiteSpace(question.Feature) ? null : reference.ExpandFeatures(question.Feature);
        return catalog.Read(async snapshot =>
        {
            var named = Named(keys);
            (KindSplit Asked, Kind Kind)[] kinds = [.. asked.Kinds.Select(k => (k, Named(k.Kind))).Where(k => k.Item2.IsKnown)];
            var landmarks = await Landmarks(snapshot, question, [.. asked.Splits.SelectMany(s => s.Landmark), .. kinds.SelectMany(k => k.Asked.Landmark)], asked.Landmarks);
            var (candidates, capped, incomplete) = await Candidates(snapshot, question, asked, named, kinds, landmarks, keys, categories, features);
            Task<IReadOnlyDictionary<Guid, Opening>> Judge(IEnumerable<Guid> ids) =>
                hours.At(snapshot, ids.ToDictionary(id => id, id => new Position(candidates[id].Position.Lat, candidates[id].Position.Lon)), question.At!);
            IReadOnlyDictionary<Guid, Opening>? opening = null;
            if (question.Opening is { } wanted)
            {
                opening = await Judge(candidates.Keys);
                candidates = candidates.Where(c => wanted.Contains(opening[c.Key].Status)).ToDictionary();
            }

            var ranked = engine.Rank(new(
                keys, landmarks, [.. kinds.Select(k => new RankKind(k.Asked.Address?.Text, k.Asked.Landmark, k.Asked.Metres))],
                [.. candidates.Select(c => new RankCandidate(
                    c.Key.ToString(), c.Value.Keys, c.Value.Name, c.Value.Address, c.Value.Position, named.Has(c.Value),
                    [.. kinds.Index().Where(k => k.Item.Kind.Has(c.Value)).Select(k => k.Index)], c.Value.Prominence, c.Value.Metres, c.Value.Doubtful))],
                MaxCandidates));
            // Candidates of a text come with the most similar first. Once some of them are not relevant, none is missing.
            var truncated = ranked.Count > question.Limit || incomplete || (capped && ranked.Count == candidates.Count);
            Guid[] found = [.. ranked.Take(question.Limit).Select(r => Guid.Parse(r.Id))];
            var hits = await places.Summaries(snapshot, found);
            opening ??= question.At is null ? null : await Judge(found);
            return await complete(snapshot, new(
                snapshot.Revision, await Coverage(snapshot, question), truncated,
                [.. found.Select(id => hits[id] with { Metres = candidates[id].Metres, Opening = opening?[id] })]));
        }, cancellationToken);
    }

    /// <summary>What the search keys of a text are the name of.</summary>
    private Kind Named(IEnumerable<string> keys) => new(reference.Named(keys), reference.NamedFeatures(keys));

    /// <summary>The well-known places and the districts that a part of the text names: `Example Books Trafalgar Square`.</summary>
    private async Task<List<Landmark>> Landmarks(CatalogSnapshot snapshot, SearchQuestion question, HashSet<string> names, LandmarkRule rule)
    {
        if (names.Count == 0)
        {
            return [];
        }

        await using var command = snapshot.Connection.Command("");
        string[] conditions =
        [
            "p.merged_into is null", "not p.withdrawn", "p.position_doubt is null", .. Area(command, question, byText: true),
            "p.search_keys @> array[n.name]", $"p.category <> all({command.Parameter(reference.Tenants.ToArray())})",
            $"(p.prominence >= {command.Parameter(rule.Prominence)} or p.category = any({command.Parameter(reference.Areas.ToArray())}))",
        ];
        command.CommandText = $"""
            select n.name, st_y(l.position::geometry), st_x(l.position::geometry)
            from unnest({command.Parameter(names.ToArray())}) n(name)
            cross join lateral (
              select p.position from catalog.place p where {string.Join(" and ", conditions)} order by p.prominence desc, p.id limit {MaxLandmarks}) l
            """;
        return await command.Rows(r => new Landmark(r.GetString(0), r.GetDouble(1), r.GetDouble(2)), snapshot.CancellationToken);
    }

    /// <returns>Whether there may be more candidates, and whether there are more that are an answer for sure.</returns>
    private async Task<(Dictionary<Guid, Candidate> Candidates, bool Capped, bool Incomplete)> Candidates(
        CatalogSnapshot snapshot, SearchQuestion question, TextQuery asked, Kind named, (KindSplit Asked, Kind Kind)[] kinds, List<Landmark> landmarks,
        string[] keys, string[]? categories, string[]? features)
    {
        await using var command = snapshot.Connection.Command("");
        var conditions = new List<string> { "p.merged_into is null", "not p.withdrawn" };
        if (!question.IncludeClosed)
        {
            conditions.Add("p.operating_status <> 'permanently_closed'");
        }

        if (question.OnlyKnownHours)
        {
            // There are many times more places without hours, and they would take the place of those that can be an answer.
            conditions.Add("p.operating_status <> 'temporarily_closed'");
            conditions.Add(question.IncludeClosed && question.Opening!.Contains(ClosedState)
                ? "(p.facts ? 'opening_hours' or p.operating_status = 'permanently_closed')" : "p.facts ? 'opening_hours'");
        }

        var point = question.Near is { } near ? Point(command, near.Lat, near.Lon) : null;
        conditions.AddRange(Area(command, question, byText: keys.Length > 0 && keys.All(k => k.Length > Prefix)));
        if (features is not null)
        {
            conditions.Add(HasFeature(command, features));
        }

        if (categories is not null || (keys.Length == 0 && features is null))
        {
            conditions.Add($"p.category = any({command.Parameter(categories ?? [.. reference.Relevant])})");
        }

        var distance = point is null ? "null::float8" : $"st_distance(p.position, {point})";
        // Only what the order depends on. The hits that make it into the answer are read as a whole afterwards.
        var columns = $"""
            p.id, p.name, p.category, p.facts #> '{"{features,value}"}', st_y(p.position::geometry), st_x(p.position::geometry), p.position_doubt is not null,
            p.search_keys, p.prominence, {distance}, catalog.address_text(p.facts)
            """;
        var limits = new List<(int Rows, bool Answers)>();
        string Select(string order, int limit, string? condition = null, bool answers = false)
        {
            limit *= question.OnlyKnownHours ? MoreWithKnownHours : 1;
            limits.Add((limit, answers));
            return $"""
                (select {columns}, {limits.Count - 1} from catalog.place p
                 where {string.Join(" and ", condition is null ? conditions : conditions.Append(condition))} order by {order} limit {limit})
                """;
        }

        if (keys.Length == 0)
        {
            // Both the nearest and the most prominent places can end up in front.
            var limit = point is null ? MaxCandidates : MaxCandidates / 2;
            command.CommandText = point is null
                ? Select(BestKnown, limit)
                : $"{Select($"p.position <-> {point}", limit)} union all {Select(BestKnown, limit)}";
        }
        else
        {
            var matches = asked.Names.Select(n => n.Text.Length > Prefix
                ? $"{command.Parameter(n.Lookup)} <% p.search_text"
                : $"p.search_text like {command.Parameter(n.Text)} || '%' or p.search_text like '% ' || {command.Parameter(n.Text)} || '%'");
            var similarity = string.Join(", ", asked.Names.Select(n => $"word_similarity({command.Parameter(n.Text)}, p.search_text)"));
            var isNamed = named.IsKnown ? IsOfKind(command, named) : "false";
            var tie = point is null ? BestKnown : $"p.position <-> {point}, p.id";
            List<string> selects = [Select($"""
                p.search_keys && {command.Parameter(keys)} desc, case when {isNamed} then 1 else greatest({similarity}) end desc, {tie}
                """, MaxCandidates, $"({string.Join(" or ", named.IsKnown ? matches.Append(isNamed) : matches)})")];
            // `Example Books High Street`: the name of some places has too little of it to be among the most similar.
            var splits = asked.Splits.Select(s => (Asked: s, Name: command.Parameter(s.Name.Text), Address: command.Parameter(s.Address.Text))).ToArray();
            string HasName(TextSplit split, string similar) => split.Name.Text.Length <= Prefix
                ? $"p.search_text ~ ('\\m' || {command.Parameter(split.Name.Text)} || '\\M')"
                : $"{command.Parameter(split.Name.Lookup)} {similar} p.search_text";
            if (splits.Length > 0)
            {
                selects.Add(Select(
                    $"greatest({string.Join(", ", splits.Select(s => $"word_similarity({s.Name}, p.search_text) + word_similarity({s.Address}, catalog.address_text(p.facts))"))}) desc, {tie}",
                    MaxAddressed,
                    $"({string.Join(" or ", splits.Select(s => $"({HasName(s.Asked, "<%")} and {command.Parameter(s.Asked.Address.Lookup)} <% catalog.address_text(p.facts))"))})"));
            }

            // `Example Books Trafalgar Square`: what is next to a landmark does not have it in its address. There are so many places
            // whose name is a little similar that comparing them takes longer than all the rest.
            var atLandmark = splits.Select(s => (s.Asked, s.Name, Near: string.Join(" or ", landmarks.Where(l => s.Asked.Landmark.Contains(l.Key))
                .Select(l => $"st_distance(p.position, {Point(command, l.Lat, l.Lon)}) <= {command.Parameter(asked.Landmarks.Metres)}"))))
                .Where(s => s.Near.Length > 0).ToArray();
            if (atLandmark.Length > 0)
            {
                selects.Add(Select(
                    $"greatest({string.Join(", ", atLandmark.Select(s => $"strict_word_similarity({s.Name}, p.search_text)"))}) desc, {tie}",
                    MaxAtLandmark,
                    $"({string.Join(" or ", atLandmark.Select(s => $"({HasName(s.Asked, "<<%")} and ({s.Near}))"))})"));
            }

            // `Pubs in Example Town`, `Example Street hotels`
            foreach (var (where, kind) in kinds)
            {
                var isOfKind = IsOfKind(command, kind);
                var around = landmarks.Where(l => where.Landmark.Contains(l.Key)).Select(l => Point(command, l.Lat, l.Lon)).ToArray();
                if (around.Length > 0)
                {
                    var metres = command.Parameter(where.Metres);
                    var ofKindNear = $"({string.Join(" or ", around.Select(p => $"st_dwithin(p.position, {p}, {metres})"))}) and {isOfKind}";
                    selects.Add(Select(BestKnown, MaxOfKind, ofKindNear, answers: true));
                    // In a whole city nobody asks for what is next to its middle.
                    if (where.Address is not null)
                    {
                        selects.Add(Select($"least({string.Join(", ", around.Select(p => $"st_distance(p.position, {p})"))}), p.id", MaxOfKind, ofKindNear, answers: true));
                    }
                }

                if (where.Address is { } address)
                {
                    selects.Add(Select(
                        $"word_similarity({command.Parameter(address.Text)}, catalog.address_text(p.facts)) desc, {tie}", MaxOfKind,
                        $"{command.Parameter(address.Lookup)} <% catalog.address_text(p.facts) and {isOfKind}"));
                }
            }

            command.CommandText = string.Join(" union all ", selects);
        }

        await snapshot.Connection.Execute(
            "select set_config('pg_trgm.word_similarity_threshold', $1, true), set_config('pg_trgm.strict_word_similarity_threshold', $2, true)",
            snapshot.CancellationToken, Similar.ToString(CultureInfo.InvariantCulture), SimilarWords.ToString(CultureInfo.InvariantCulture));
        var candidates = new Dictionary<Guid, Candidate>();
        var rows = new int[limits.Count];
        await using var reader = await command.ExecuteReaderAsync(snapshot.CancellationToken);
        while (await reader.ReadAsync(snapshot.CancellationToken))
        {
            rows[reader.GetInt32(11)]++;
            candidates.TryAdd(reader.GetGuid(0), new(
                reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? [] : [.. reader.GetFieldValue<JsonElement>(3).Deserialize<Feature[]>(CatalogEngine.Json)!.Select(f => f.Key)],
                new(reader.GetDouble(4), reader.GetDouble(5)), reader.GetBoolean(6),
                reader.GetFieldValue<string[]>(7), reader.GetFloat(8), reader.IsDBNull(9) ? null : Math.Round(reader.GetDouble(9), 1), reader.GetString(10)));
        }

        bool[] full = [.. rows.Zip(limits, (r, limit) => r >= limit.Rows)];
        return (candidates, full.Contains(true), full.Zip(limits).Any(f => f.First && f.Second.Answers));
    }

    private static string IsOfKind(NpgsqlCommand command, Kind kind) => (kind.Categories, kind.Features) switch
    {
        ({ Length: > 0 }, { Length: > 0 }) => $"(p.category = any({command.Parameter(kind.Categories)}) or {HasFeature(command, kind.Features)})",
        ({ Length: > 0 }, _) => $"p.category = any({command.Parameter(kind.Categories)})",
        _ => HasFeature(command, kind.Features),
    };

    /// <summary>Whether a place has one of the features, as the index of them compares it.</summary>
    private static string HasFeature(NpgsqlCommand command, string[] features) =>
        $"(p.facts ? 'features' and ({string.Join(" or ", features.Select(f =>
            $"(p.facts #> '{{features,value}}') @> {command.Parameter(JsonSerializer.Serialize(new[] { new { key = f } }))}::jsonb"))}))";

    private static IEnumerable<string> Area(NpgsqlCommand command, SearchQuestion question, bool byText)
    {
        // The planner does not know that comparing a text takes longer than reading a row. With the index of the area it would
        // compare the names of a whole city, so with a text long enough for its own index the area has none.
        if (question is { Near: { } near, Radius: { } radius })
        {
            var (point, metres) = (Point(command, near.Lat, near.Lon), command.Parameter(radius));
            yield return byText ? $"st_distance(p.position, {point}) <= {metres}" : $"st_dwithin(p.position, {point}, {metres})";
        }

        if (question.Box is { } box)
        {
            yield return byText
                ? $"st_x(p.position::geometry) between {command.Parameter(box.West)} and {command.Parameter(box.East)} and st_y(p.position::geometry) between {command.Parameter(box.South)} and {command.Parameter(box.North)}"
                : $"p.position::geometry && {Envelope(command, box)}";
        }
    }

    private static async Task<Coverage> Coverage(CatalogSnapshot snapshot, SearchQuestion question)
    {
        await using var command = snapshot.Connection.Command("");
        var areas = new List<string>();
        if (question.Box is { } box)
        {
            areas.Add(Envelope(command, box));
        }

        if (question is { Near: { } near, Radius: { } radius })
        {
            areas.Add($"st_buffer({Point(command, near.Lat, near.Lon)}, {command.Parameter(radius)})::geometry");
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

    private static string Point(NpgsqlCommand command, double lat, double lon) =>
        $"st_setsrid(st_makepoint({command.Parameter(lon)}, {command.Parameter(lat)}), 4326)::geography";

    private static string Envelope(NpgsqlCommand command, (double West, double South, double East, double North) box) =>
        $"st_makeenvelope({command.Parameter(box.West)}, {command.Parameter(box.South)}, {command.Parameter(box.East)}, {command.Parameter(box.North)}, 4326)";

    private static string[]? States(string? opening)
    {
        if (string.IsNullOrWhiteSpace(opening))
        {
            return null;
        }

        var states = opening.Split(',', StringSplitOptions.TrimEntries);
        return states.All(s => s is "open" or ClosedState or UnknownState)
            ? states
            : throw ProblemException.Invalid("'opening' must be one or more of open, closed and unknown, separated by commas.");
    }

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

    /// <summary>The categories and features that a text is the name of.</summary>
    private sealed record Kind(string[] Categories, string[] Features)
    {
        public bool IsKnown => Categories.Length > 0 || Features.Length > 0;

        public bool Has(Candidate place) => Categories.Contains(place.Category) || place.Features.Any(Features.Contains);
    }

    private sealed record Candidate(
        string Name, string Category, string[] Features, GeoPosition Position, bool Doubtful, string[] Keys, double Prominence, double? Metres, string Address);
}
