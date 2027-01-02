using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Npgsql;

namespace Gkp.Platform.Search;

internal sealed record Candidate(
    string Name, string Category, string[] Features, GeoPosition Position, bool Doubtful, string[] Keys, double Prominence, double? Metres, string Address,
    string Street);

/// <param name="Full">Whether these are as many places as the selection may have.</param>
internal readonly record struct Selected(int Rows, bool Full);

/// <summary>The places that may be an answer to a question, collected with one query after the other.</summary>
internal sealed class Candidates(
    CatalogSnapshot snapshot, SearchQuestion question, Reference reference, string[] keys, string[]? categories, string[]? features)
{
    public Dictionary<Guid, Candidate> Found { get; } = [];

    /// <summary>Whether the question names no kind of place, neither by category nor by feature.</summary>
    public bool OfAllKinds => categories is null && features is null;

    /// <summary>There may be more candidates.</summary>
    public bool Capped { get; private set; }

    /// <summary>There are more that are an answer for sure.</summary>
    public bool Incomplete { get; set; }

    /// <summary>
    /// Keeps the best of several selections: those with exactly the name, and then the nearest or the best known. The engine would put
    /// a place that nobody knows first, only because it has the word in its name.
    /// </summary>
    public void Trim(int most)
    {
        most *= question.OnlyKnownHours ? PlaceSearch.MoreWithKnownHours : 1;
        var rest = Found.OrderByDescending(c => c.Value.Keys.Intersect(keys).Any()).ThenBy(c => c.Value.Metres ?? 0)
            .ThenBy(c => c.Value.Doubtful).ThenByDescending(c => c.Value.Prominence).ThenBy(c => c.Key).Skip(most).Select(c => c.Key).ToArray();
        foreach (var place in rest)
        {
            Found.Remove(place);
        }
    }

    public CandidateQuery Query() => new(this, snapshot.Connection.Command(""), question);

    /// <summary>What every candidate has to fulfil, besides the area.</summary>
    internal List<string> Conditions(NpgsqlCommand command)
    {
        var conditions = new List<string>(["p.merged_into is null", "not p.withdrawn", .. InIndex(command)]);
        if (question.OnlyKnownHours)
        {
            // There are many times more places without hours, and they would take the place of those that can be an answer.
            conditions.Add("p.operating_status <> 'temporarily_closed'");
            conditions.Add(question.IncludeClosed && question.Opening!.Contains(PlaceSearch.ClosedState)
                ? "(p.facts ? 'opening_hours' or p.operating_status = 'permanently_closed')" : "p.facts ? 'opening_hours'");
        }

        if (features is not null)
        {
            conditions.Add(PlaceSearch.HasFeature(command, features));
        }

        return conditions;
    }

    /// <summary>Those of the conditions that the index of the best known places can check.</summary>
    internal IEnumerable<string> InIndex(NpgsqlCommand command)
    {
        if (!question.IncludeClosed)
        {
            yield return "p.operating_status <> 'permanently_closed'";
        }

        if (categories is not null || (keys.Length == 0 && features is null))
        {
            yield return $"p.category = any({command.Parameter(categories ?? [.. reference.Relevant])})";
        }
    }

    internal async Task<Selected[]> Read(NpgsqlCommand command, IReadOnlyList<(int Rows, bool Answers)> limits)
    {
        var rows = new int[limits.Count];
        await using var reader = await command.ExecuteReaderAsync(snapshot.CancellationToken);
        while (await reader.ReadAsync(snapshot.CancellationToken))
        {
            rows[reader.GetInt32(12)]++;
            Found.TryAdd(reader.GetGuid(0), new(
                reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? [] : [.. reader.GetFieldValue<JsonElement>(3).Deserialize<Feature[]>(CatalogEngine.Json)!.Select(f => f.Key)],
                new(reader.GetDouble(4), reader.GetDouble(5)), reader.GetBoolean(6),
                reader.GetFieldValue<string[]>(7), reader.GetFloat(8), reader.IsDBNull(9) ? null : Math.Round(reader.GetDouble(9), 1), reader.GetString(10),
                reader.GetString(11)));
        }

        foreach (var ((most, answers), read) in limits.Zip(rows))
        {
            Capped |= read >= most;
            Incomplete |= answers && read >= most;
        }

        return [.. limits.Zip(rows, (limit, read) => new Selected(read, read >= limit.Rows))];
    }
}

/// <summary>One query with several selections of candidates, each with an order and a limit of its own.</summary>
internal sealed class CandidateQuery : IAsyncDisposable
{
    /// <summary>Up to this many metres the places of a kind are few enough to read all of them.</summary>
    private const double Small = 5_000;

    /// <summary>How many of the best known places are read from their index.</summary>
    private const int BestKnownRead = 10_000;

    /// <summary>The same for a word that many places have. The search stops long before for most of them.</summary>
    private const int FrequentRead = 1_000_000;

    /// <summary>The same for the name of a kind. Most of its places are found by their category already.</summary>
    private const int FrequentKindRead = 100_000;

    private readonly Candidates _candidates;
    private readonly SearchQuestion _question;
    private readonly string _columns;
    private readonly string _conditions;
    private readonly List<string> _selects = [];
    private readonly List<(int Rows, bool Answers)> _limits = [];

    public CandidateQuery(Candidates candidates, NpgsqlCommand command, SearchQuestion question)
    {
        (_candidates, Command, _question) = (candidates, command, question);
        Point = question.Near is { } near ? PlaceSearch.Point(command, near.Lat, near.Lon) : null;
        Tie = Point is null ? PlaceSearch.BestKnown : $"p.position <-> {Point}, p.id";
        _conditions = string.Join(" and ", candidates.Conditions(command));
        // Only what the order depends on. The hits that make it into the answer are read as a whole afterwards.
        _columns = $"""
            p.id, p.name, p.category, p.facts #> '{"{features,value}"}', st_y(p.position::geometry), st_x(p.position::geometry), p.position_doubt is not null,
            p.search_keys, p.prominence, {(Point is null ? "null::float8" : $"st_distance(p.position, {Point})")}, catalog.address_text(p.facts),
            coalesce({PlaceSearch.Street}, '')
            """;
    }

    public NpgsqlCommand Command { get; }

    public string? Point { get; }

    /// <summary>The order of places that are equally good otherwise.</summary>
    public string Tie { get; }

    /// <param name="answers">Whether each of them is an answer for sure.</param>
    /// <param name="byText">Whether the condition has a better index than the area, see <see cref="PlaceSearch.Area"/>.</param>
    public void Select(string order, int limit, string? condition = null, bool answers = false, bool byText = true)
    {
        var conditions = PlaceSearch.Area(Command, _question, byText).Prepend(_conditions);
        Add(order, limit, answers, condition is null ? conditions : conditions.Append(condition));
    }

    /// <summary>Those among the best known places of the catalog that are in the area and fulfil a condition on their search text.</summary>
    /// <param name="read">How many of the best known places are looked at.</param>
    /// <param name="first">With so many of them the search stops. Without it, it looks at all.</param>
    public void SelectBestKnown(string? condition, int limit, int read = BestKnownRead, int? first = null)
    {
        // Everything inside is in the index, so no place is read that is not among them.
        var inIndex = PlaceSearch.Area(Command, _question, byText: true).Concat(_candidates.InIndex(Command));
        if (condition is not null)
        {
            inIndex = inIndex.Append(condition);
        }

        Select(PlaceSearch.BestKnown, limit, $"""
            p.id = any(array(
              select p.id from (
                select id, search_text, operating_status, category, position from catalog.place
                where merged_into is null and not withdrawn and position_doubt is null order by prominence desc, id limit {read}) p
              where {string.Join(" and ", inIndex)}{(first is null ? "" : $" limit {first}")}))
            """);
    }

    /// <summary>The best known places of a kind, everywhere in the area of the question or around some points.</summary>
    /// <param name="nearest">Also those next to the points.</param>
    public void SelectOfKind(PlaceSearch.Kind kind, int limit, IReadOnlyList<Landmark>? around = null, double metres = 0, bool nearest = false)
    {
        var points = around?.Select(l => PlaceSearch.Point(Command, l.Lat, l.Lon)).ToArray() ?? [];
        var reach = points.Length > 0 ? metres : _question.Reach;
        if (reach > Small && kind.Features.Length == 0 && (points.Length > 0 || Point is null))
        {
            var far = points.Length == 0 ? [] : new[] { $"({string.Join(" or ", points.Select(p => $"st_distance(p.position, {p}) <= {Command.Parameter(metres)}"))})" };
            // Each category in the order of its index. That stops as soon as there are enough.
            Add(PlaceSearch.BestKnown, limit, points.Length > 0, [], $"""
                (select o.* from unnest({Command.Parameter(kind.Categories)}) c(key) cross join lateral (
                  select * from catalog.place p where p.category = c.key and p.merged_into is null and not p.withdrawn
                    and {Unestimated([_conditions, .. PlaceSearch.Area(Command, _question, byText: true), .. far])}
                  order by {PlaceSearch.BestKnown} limit {Rows(limit)}) o)
                """);
            return;
        }

        var ofKind = PlaceSearch.IsOfKind(Command, kind);
        if (points.Length == 0)
        {
            Select(Tie, limit, _question.Box is { } box && reach <= Small ? $"{ofKind} and {Within(box, reach)}" : ofKind, byText: _question.Box is not null);
            return;
        }

        var near = $"({string.Join(" or ", points.Select(p => $"st_dwithin(p.position, {p}, {Command.Parameter(metres)})"))}) and {ofKind}";
        Select(PlaceSearch.BestKnown, limit, near, answers: true);
        if (nearest)
        {
            Select($"least({string.Join(", ", points.Select(p => $"st_distance(p.position, {p})"))}), p.id", limit, near, answers: true);
        }
    }

    /// <summary>
    /// The best known places with a word that thousands have in their name, without reading all of them. In a small area, or around
    /// the point of the question, all of them are read with the index of the position.
    /// </summary>
    /// <param name="ofKind">Whether the word names a kind, whose places are selected as well.</param>
    public void SelectFrequent(string order, int limit, string[] keys, string condition, bool ofKind)
    {
        // The index of landmarks has exactly these.
        Select(PlaceSearch.BestKnown, limit, $"p.search_keys && {Command.Parameter(keys)} and (p.prominence >= 0.5::float8 or p.category = 'district')");
        if (_question.Reach <= Small)
        {
            Select(order, limit, condition, byText: false);
            return;
        }

        // Most of the places drop out when only those with a feature or with known hours are wanted.
        SelectBestKnown(condition, limit, ofKind ? FrequentKindRead : FrequentRead, _question.OnlyKnownHours || _question.Feature is not null ? 20 * limit : limit);
        if (Point is not null)
        {
            Select(order, limit, $"st_dwithin(p.position, {Point}, {Command.Parameter(Small)}) and {condition}");
        }
    }

    /// <summary>The nearest places in a circle, from the index of the position.</summary>
    public void SelectNearest(int limit) =>
        Add(Tie, limit, answers: false, ["p.merged_into is null", "not p.withdrawn", .. PlaceSearch.Area(Command, _question, byText: false), Unestimated([_conditions])]);

    /// <summary>
    /// The planner takes an area for almost empty, and then it reads and sorts everything instead of following an index in the order
    /// of the answer. It has no estimate for this expression and expects half of the places.
    /// </summary>
    private static string Unestimated(IEnumerable<string> conditions) => $"coalesce({string.Join(" and ", conditions)}, false)";

    /// <summary>The index of kinds knows circles only.</summary>
    private string Within((double West, double South, double East, double North) box, double reach) =>
        $"st_dwithin(p.position, {PlaceSearch.Point(Command, (box.South + box.North) / 2, (box.West + box.East) / 2)}, {Command.Parameter(reach)})";

    private int Rows(int limit) => limit * (_question.OnlyKnownHours ? PlaceSearch.MoreWithKnownHours : 1);

    private void Add(string order, int limit, bool answers, IEnumerable<string> conditions, string from = "catalog.place")
    {
        var where = string.Join(" and ", conditions);
        _selects.Add($"(select {_columns}, {_limits.Count} from {from} p {(where.Length > 0 ? $"where {where}" : "")} order by {order} limit {Rows(limit)})");
        _limits.Add((Rows(limit), answers));
    }

    public Task<Selected[]> Read()
    {
        if (_selects.Count == 0)
        {
            return Task.FromResult(Array.Empty<Selected>());
        }

        Command.CommandText = string.Join(" union all ", _selects);
        return _candidates.Read(Command, _limits);
    }

    public ValueTask DisposeAsync() => Command.DisposeAsync();
}
