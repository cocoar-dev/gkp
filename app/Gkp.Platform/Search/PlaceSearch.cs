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

    /// <summary>How far the area goes from its middle, in metres.</summary>
    public double Reach => Radius ?? (Box is { } box
        ? 112_500 / 2 * double.Hypot(box.North - box.South, (box.East - box.West) * Math.Cos(double.DegreesToRadians(Math.Min(Math.Abs(box.South), Math.Abs(box.North)))))
        : double.PositiveInfinity);
}

/// <summary>Selects candidates with the indexes of the database. Their order is up to the engine.</summary>
public sealed class PlaceSearch(CatalogReader catalog, PlaceReader places, OpeningHours hours, CatalogEngine engine, Reference reference)
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;
    public const string UnknownState = "unknown";
    internal const string ClosedState = "closed";
    private const int MaxCandidates = 300;

    /// <summary>So many places with every word of the text are an answer without any whose name is only similar. So is one that is well known.</summary>
    private const int Enough = 100;

    /// <summary>The same for places of a kind or a name that are also where the text says.</summary>
    private const int Answered = 2;

    /// <summary>How many times more candidates are read when most of them may drop out: at midnight few places are open.</summary>
    internal const int MoreWithKnownHours = 3;

    /// <summary>Candidates whose name and address share the text. The name has to match as well, so they are few.</summary>
    private const int MaxAddressed = 100;

    /// <summary>Candidates with the number of a house and a street that starts like the one in the text, or with its postcode.</summary>
    private const int MaxAtAddress = 100;

    /// <summary>Candidates at a landmark that the text names, and how many places of its name can be the one that is meant.</summary>
    private const int MaxAtLandmark = 100;
    private const int MaxLandmarks = 3;

    /// <summary>Candidates of a kind that the text asks for somewhere: the best known, the nearest, and those with the address.</summary>
    private const int MaxOfKind = 100;

    /// <summary>The order of a place <c>p</c> when nothing else decides. The engine puts doubtful places last as well.</summary>
    internal const string BestKnown = "p.position_doubt is not null, p.prominence desc, p.id";

    /// <summary>The street of a place <c>p</c> with the number of the house, as the index of them has it.</summary>
    internal const string Street = "p.facts #>> '{address,value,street}'";

    /// <summary>More places than these with the words of a text are too many to read and sort all of them.</summary>
    private const int Frequent = 5_000;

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
            var selected = new Candidates(snapshot, question, reference, keys, categories, features);
            List<Landmark> landmarks = [];
            IReadOnlyList<RankedCandidate> Ranked(Dictionary<Guid, Candidate> found) => engine.Rank(new(
                keys, landmarks, [.. kinds.Select(k => new RankKind(k.Asked.Address?.Text, k.Asked.Landmark, k.Asked.Metres))],
                asked.Address?.Text,
                [.. found.Select(c => new RankCandidate(
                    c.Key.ToString(), c.Value.Keys, c.Value.Name, c.Value.Address, c.Value.Street, c.Value.Position, named.Has(c.Value),
                    [.. kinds.Index().Where(k => k.Item.Kind.Has(c.Value)).Select(k => k.Index)], c.Value.Prominence, c.Value.Metres, c.Value.Doubtful))],
                MaxCandidates));
            if (keys.Length == 0)
            {
                await Around(selected);
            }
            else
            {
                await snapshot.Connection.Execute(
                    // With less memory the database forgets which rows of a page it wants, and compares all of them.
                    "select set_config('pg_trgm.word_similarity_threshold', $1, true), set_config('pg_trgm.strict_word_similarity_threshold', $2, true), set_config('work_mem', '16MB', true)",
                    snapshot.CancellationToken, Similar.ToString(CultureInfo.InvariantCulture), SimilarWords.ToString(CultureInfo.InvariantCulture));
                await Direct(snapshot, selected, keys, named);
                var known = selected.Found.Values.Where(c => !c.Doubtful && c.Prominence >= asked.Landmarks.Prominence).ToArray();
                // One or two letters are only compared with the best known places, so one of them says nothing about the others.
                var enough = (known.Length > 0 && keys.Any(k => k.Length > Prefix)) || selected.Found.Count >= Enough;
                // `Example Museum` is this one, and not every museum in Example.
                if (known.Any(c => c.Keys.Intersect(keys).Any()))
                {
                    kinds = [];
                }

                var atAddress = false;
                if (asked.Address is { } address)
                {
                    await AtAddress(selected, address);
                    atAddress = Ranked(selected.Found).Any(r => r.AtAddress);
                }

                if (!enough || kinds.Length > 0)
                {
                    landmarks = await Landmarks(
                        snapshot, question, [.. enough ? [] : asked.Splits.SelectMany(s => s.Landmark), .. kinds.SelectMany(k => k.Asked.Landmark)], asked.Landmarks);
                    await Further(snapshot, selected, asked, kinds, landmarks, keys, addressed: !enough, similar: !enough && !atAddress);
                }
            }

            var (candidates, capped, incomplete) = (selected.Found, selected.Capped, selected.Incomplete);
            Task<IReadOnlyDictionary<Guid, Opening>> Judge(IEnumerable<Guid> ids) =>
                hours.At(snapshot, ids.ToDictionary(id => id, id => new Position(candidates[id].Position.Lat, candidates[id].Position.Lon)), question.At!);
            IReadOnlyDictionary<Guid, Opening>? opening = null;
            if (question.Opening is { } wanted)
            {
                opening = await Judge(candidates.Keys);
                candidates = candidates.Where(c => wanted.Contains(opening[c.Key].Status)).ToDictionary();
            }

            var ranked = Ranked(candidates);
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

    /// <summary>
    /// The places whose name has every word of the text. Comparing names by their similarity takes many times longer, and is only
    /// needed when these are not enough. A text that names a kind of place is about all of that kind as well.
    /// </summary>
    private static async Task Direct(CatalogSnapshot snapshot, Candidates candidates, string[] keys, Kind named)
    {
        if (keys.All(k => k.Length <= Prefix))
        {
            await using var known = candidates.Query();
            known.SelectBestKnown($"({string.Join(" or ", keys.Select(k => StartsWord(known.Command, k)))})", MaxCandidates);
            await known.Read();
            // Less known ones start with it as well.
            candidates.Incomplete |= candidates.Found.Count >= Enough;
            return;
        }

        // Without a longer word there is nothing that an index finds.
        var words = keys.Select(k => k.Split(' ')).Where(k => k.Any(w => w.Length > Prefix)).ToArray();
        if (words.Length == 0)
        {
            return;
        }

        string HasWords(NpgsqlCommand command) =>
            $"({string.Join(" or ", words.Select(k => $"({string.Join(" and ", k.Select(w => named.IsKnown ? IsWord(command, w) : HasWord(command, w)))})"))})";
        if (await IsFrequent(snapshot, HasWords))
        {
            await using var best = candidates.Query();
            best.SelectFrequent(NameOrder(best, keys), MaxCandidates, keys, HasWords(best.Command), named.IsKnown);
            if (named.IsKnown)
            {
                best.SelectOfKind(named, MaxCandidates);
            }

            await best.Read();
            if (candidates.Found.Count >= Enough)
            {
                candidates.Incomplete = true;
                candidates.Trim(MaxCandidates);
                return;
            }
        }

        await using var query = candidates.Query();
        query.Select(NameOrder(query, keys), MaxCandidates, HasWords(query.Command));
        if (named.IsKnown)
        {
            query.SelectOfKind(named, MaxCandidates);
        }

        await query.Read();
        candidates.Trim(MaxCandidates);
    }

    /// <summary>Whether a condition that an index answers holds for more places than can be read. Stops as soon as it knows.</summary>
    private static async Task<bool> IsFrequent(CatalogSnapshot snapshot, Func<NpgsqlCommand, string> condition)
    {
        await using var command = snapshot.Connection.Command("");
        command.CommandText = $"""
            select exists(select from catalog.place p where p.merged_into is null and not p.withdrawn and {condition(command)} offset {Frequent})
            """;
        return (bool)(await command.ExecuteScalarAsync(snapshot.CancellationToken))!;
    }

    /// <summary>Both the nearest and the most prominent places can end up in front.</summary>
    private static async Task Around(Candidates candidates)
    {
        await using var query = candidates.Query();
        var limit = query.Point is null ? MaxCandidates : MaxCandidates / 2;
        query.SelectBestKnown(null, limit);
        if (query.Point is not null)
        {
            if (candidates.OfAllKinds)
            {
                query.SelectNearest(limit);
            }
            else
            {
                query.Select(query.Tie, limit, byText: false);
            }
        }

        if ((await query.Read())[0].Full)
        {
            return;
        }

        // Too few of the best known places are here, so the others count as well.
        await using var all = candidates.Query();
        all.Select(BestKnown, limit, byText: false);
        await all.Read();
    }

    /// <summary>Everything else that may be an answer to a text. Here as well, similar names are only compared without a better answer.</summary>
    /// <param name="addressed">Whether to look for names with an address, too.</param>
    /// <param name="similar">Whether to look for similar names, too. That takes longer than everything else.</param>
    private static async Task Further(
        CatalogSnapshot snapshot, Candidates candidates, TextQuery asked, (KindSplit Asked, Kind Kind)[] kinds, List<Landmark> landmarks, string[] keys, bool addressed,
        bool similar)
    {
        var around = kinds.Select(k => landmarks.Where(l => k.Asked.Landmark.Contains(l.Key)).ToArray()).ToArray();
        await using var query = candidates.Query();
        // `Pubs in Example Town`
        foreach (var ((where, kind), near) in kinds.Zip(around).Where(k => k.Second.Length > 0))
        {
            // In a whole city nobody asks for what is next to its middle.
            query.SelectOfKind(kind, MaxOfKind, near, where.Metres, nearest: where.Address is not null);
        }

        // `Example Street hotels`. A city is in the address of too many places to read them, and those around its middle are selected already.
        List<(KindSplit Asked, Kind Kind)> kindsWithAddress = [];
        foreach (var (kind, near) in kinds.Zip(around))
        {
            if (near.Length == 0 || kind.Asked.Address is not { } address || HasAddress(new(), address) is null
                || !await IsFrequent(snapshot, command => HasAddress(command, address)!))
            {
                kindsWithAddress.Add(kind);
            }
        }

        void SelectWithAddress(CandidateQuery query, Func<AskedText, string?> has)
        {
            foreach (var (where, kind) in kindsWithAddress)
            {
                if (where.Address is { } address && has(address) is { } condition)
                {
                    query.Select(
                        $"word_similarity({query.Command.Parameter(address.Text)}, catalog.address_text(p.facts)) desc, {query.Tie}", MaxOfKind,
                        $"{condition} and {IsOfKind(query.Command, kind)}");
                }
            }
        }

        SelectWithAddress(query, address => HasAddress(query.Command, address));
        if (addressed)
        {
            SelectAddressed(query, asked, landmarks);
        }

        if ((await query.Read()).Sum(s => s.Rows) >= Answered)
        {
            return;
        }

        await using var further = candidates.Query();
        if (similar)
        {
            SelectSimilar(further, asked, landmarks, keys);
        }

        SelectWithAddress(further, address => $"{further.Command.Parameter(address.Lookup)} <% catalog.address_text(p.facts)");
        await further.Read();
    }

    /// <summary>`9 Example Street, Town`: what may be in this house, and what has its postcode.</summary>
    private static async Task AtAddress(Candidates candidates, AskedAddress address)
    {
        await using var query = candidates.Query();
        var order = $"word_similarity({query.Command.Parameter(address.Text)}, catalog.address_text(p.facts)) desc, {query.Tie}";
        if (address.Doors.Count > 0)
        {
            var doors = string.Join(" || ", address.Doors.Select(d => $"catalog.address_doors({query.Command.Parameter(d)})"));
            query.Select(order, MaxAtAddress, $"catalog.address_doors({Street}) && ({doors})");
        }

        if (address.Postcode is { } postcode)
        {
            query.Select(order, MaxAtAddress, $"catalog.address_text(p.facts) ilike '%' || {query.Command.Parameter(postcode)} || '%'");
        }

        await query.Read();
    }

    /// <summary>Places with every word of the name, and at the landmark or with every word of the address that says where.</summary>
    private static void SelectAddressed(CandidateQuery query, TextQuery asked, List<Landmark> landmarks)
    {
        var command = query.Command;
        var splits = new List<string>();
        foreach (var split in asked.Splits.Where(s => s.Name.Text.Split(' ').Any(w => w.Length > Prefix)))
        {
            string[] places = [
                .. HasAddress(command, split.Address) is { } address ? [address] : Array.Empty<string>(),
                .. AtLandmark(command, split, landmarks, asked.Landmarks.Metres)];
            if (places.Length > 0)
            {
                splits.Add($"({string.Join(" and ", split.Name.Text.Split(' ').Select(w => HasWord(command, w)))} and ({string.Join(" or ", places)}))");
            }
        }

        if (splits.Count > 0)
        {
            query.Select(query.Tie, MaxAddressed, $"({string.Join(" or ", splits)})");
        }
    }

    /// <summary>Every word of an address that the index looks for, or null when they are too short for it.</summary>
    private static string? HasAddress(NpgsqlCommand command, AskedText address)
    {
        string[] words = [.. address.Lookup.Split(' ').Where(w => w.Length > Prefix)
            .Select(w => $"catalog.address_text(p.facts) ilike '%' || {command.Parameter(Escape(w))} || '%'")];
        return words.Length > 0 ? $"({string.Join(" and ", words)})" : null;
    }

    private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static IEnumerable<string> AtLandmark(NpgsqlCommand command, TextSplit split, List<Landmark> landmarks, double metres) => landmarks
        .Where(l => split.Landmark.Contains(l.Key)).Select(l => $"st_distance(p.position, {Point(command, l.Lat, l.Lon)}) <= {command.Parameter(metres)}");

    private static void SelectSimilar(CandidateQuery query, TextQuery asked, List<Landmark> landmarks, string[] keys)
    {
        var command = query.Command;
        var matches = asked.Names.Select(n => n.Text.Length > Prefix
            ? $"{command.Parameter(n.Lookup)} <% p.search_text"
            : $"p.search_text like {command.Parameter(n.Text)} || '%' or p.search_text like '% ' || {command.Parameter(n.Text)} || '%'");
        // A text of one or two letters is similar to nothing, and an area has fewer places than start with it.
        query.Select(NameOrder(query, keys), MaxCandidates, $"({string.Join(" or ", matches)})", byText: keys.All(k => k.Length > Prefix));

        // `Example Books High Street`: the name of some places has too little of it to be among the most similar.
        var splits = asked.Splits.Select(s => (Asked: s, Name: command.Parameter(s.Name.Text), Address: command.Parameter(s.Address.Text))).ToArray();
        string HasName(TextSplit split, string similar) => split.Name.Text.Length <= Prefix
            ? IsWord(command, split.Name.Text)
            : $"{command.Parameter(split.Name.Lookup)} {similar} p.search_text";
        if (splits.Length > 0)
        {
            query.Select(
                $"greatest({string.Join(", ", splits.Select(s => $"word_similarity({s.Name}, p.search_text) + word_similarity({s.Address}, catalog.address_text(p.facts))"))}) desc, {query.Tie}",
                MaxAddressed,
                $"({string.Join(" or ", splits.Select(s => $"({HasName(s.Asked, "<%")} and {command.Parameter(s.Asked.Address.Lookup)} <% catalog.address_text(p.facts))"))})");
        }

        // `Example Books Trafalgar Square`: what is next to a landmark does not have it in its address. There are so many places
        // whose name is a little similar that comparing them takes longer than all the rest.
        var atLandmark = splits.Select(s => (s.Asked, s.Name, Near: string.Join(" or ", AtLandmark(command, s.Asked, landmarks, asked.Landmarks.Metres))))
            .Where(s => s.Near.Length > 0).ToArray();
        if (atLandmark.Length > 0)
        {
            query.Select(
                $"greatest({string.Join(", ", atLandmark.Select(s => $"strict_word_similarity({s.Name}, p.search_text)"))}) desc, {query.Tie}",
                MaxAtLandmark,
                $"({string.Join(" or ", atLandmark.Select(s => $"({HasName(s.Asked, "<<%")} and ({s.Near}))"))})");
        }
    }

    private static string NameOrder(CandidateQuery query, string[] keys)
    {
        var similarity = string.Join(", ", keys.Select(k => $"word_similarity({query.Command.Parameter(k)}, p.search_text)"));
        return $"p.search_keys && {query.Command.Parameter(keys)} desc, greatest({similarity}) desc, {query.Tie}";
    }

    /// <summary>Also inside of a word: a `Hauptbahnhof` is a `Bahnhof`. One or two letters have to start one.</summary>
    private static string HasWord(NpgsqlCommand command, string word) => word.Length > Prefix
        ? $"p.search_text like '%' || {command.Parameter(word)} || '%'"
        : StartsWord(command, word);

    /// <summary>For the name of a kind: a `Publisher` is no `Pub`.</summary>
    private static string IsWord(NpgsqlCommand command, string word) => $"p.search_text ~ ('\\m' || {command.Parameter(word)} || '\\M')";

    /// <summary>Written so that no index is asked: a letter or two are in most names.</summary>
    private static string StartsWord(NpgsqlCommand command, string word) => $"' ' || p.search_text like '% ' || {command.Parameter(word)} || '%'";

    internal static string IsOfKind(NpgsqlCommand command, Kind kind) => (kind.Categories, kind.Features) switch
    {
        ({ Length: > 0 }, { Length: > 0 }) => $"(p.category = any({command.Parameter(kind.Categories)}) or {HasFeature(command, kind.Features)})",
        ({ Length: > 0 }, _) => $"p.category = any({command.Parameter(kind.Categories)})",
        _ => HasFeature(command, kind.Features),
    };

    /// <summary>Whether a place has one of the features, as the index of them compares it.</summary>
    internal static string HasFeature(NpgsqlCommand command, string[] features) =>
        $"(p.facts ? 'features' and ({string.Join(" or ", features.Select(f =>
            $"(p.facts #> '{{features,value}}') @> {command.Parameter(JsonSerializer.Serialize(new[] { new { key = f } }))}::jsonb"))}))";

    internal static IEnumerable<string> Area(NpgsqlCommand command, SearchQuestion question, bool byText)
    {
        // The planner does not know that comparing a text takes longer than reading a row. With the index of the area it would
        // compare the names of a whole city, so with a text long enough for its own index the area has none.
        if (question is { Near: { } near, Radius: { } radius })
        {
            var (point, metres) = (Point(command, near.Lat, near.Lon), command.Parameter(radius));
            if (byText && Around(near, radius) is { } around)
            {
                // Comparing numbers takes much less time than the distance.
                yield return Between(command, around);
            }

            yield return byText ? $"st_distance(p.position, {point}) <= {metres}" : $"st_dwithin(p.position, {point}, {metres})";
        }

        if (question.Box is { } box)
        {
            yield return byText
                ? Between(command, box)
                : $"p.position::geometry && {Envelope(command, box)}";
        }
    }

    private static string Between(NpgsqlCommand command, (double West, double South, double East, double North) box) =>
        $"st_x(p.position::geometry) between {command.Parameter(box.West)} and {command.Parameter(box.East)} and st_y(p.position::geometry) between {command.Parameter(box.South)} and {command.Parameter(box.North)}";

    /// <summary>A box with a whole circle, or none at the poles and at the date line.</summary>
    private static (double West, double South, double East, double North)? Around(Position point, double radius)
    {
        var north = radius / 110_000;
        var east = north / Math.Cos(double.DegreesToRadians(Math.Min(Math.Abs(point.Lat) + north, 89)));
        return Math.Abs(point.Lat) + north < 89 && Math.Abs(point.Lon) + east < 180
            ? (point.Lon - east, point.Lat - north, point.Lon + east, point.Lat + north)
            : null;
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

    internal static string Point(NpgsqlCommand command, double lat, double lon) =>
        $"st_setsrid(st_makepoint({command.Parameter(lon)}, {command.Parameter(lat)}), 4326)::geography";

    internal static string Envelope(NpgsqlCommand command, (double West, double South, double East, double North) box) =>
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
    internal sealed record Kind(string[] Categories, string[] Features)
    {
        public bool IsKnown => Categories.Length > 0 || Features.Length > 0;

        public bool Has(Candidate place) => Categories.Contains(place.Category) || place.Features.Any(Features.Contains);
    }
}
