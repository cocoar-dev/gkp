using System.Text.Json;

namespace Gkp.Engine;

public readonly record struct GeoPosition(double Lat, double Lon);

/// <summary>What is known about a place or a source record when the two are compared.</summary>
public record PlaceDescription
{
    public required string Name { get; init; }
    public IReadOnlyList<string> Aliases { get; init; } = [];
    public required GeoPosition Position { get; init; }
    public string? Category { get; init; }
    public string? CategoryGroup { get; init; }

    /// <summary>Places of the category cover hectares, and sources put them far apart.</summary>
    public bool Spacious { get; init; }

    /// <summary>Whether places of the category have others in them, such as a district. Null without a category.</summary>
    public bool? Area { get; init; }

    /// <summary>Businesses of the category come and go in rooms that stay, so another name is another place.</summary>
    public bool Tenant { get; init; }

    public string? Street { get; init; }
    public string? Locality { get; init; }
    public string? Website { get; init; }
    public string? Phone { get; init; }
}

public sealed record MatchCandidate : PlaceDescription
{
    public required string Id { get; init; }
}

/// <param name="Incomplete">There are more candidates than passed on, so none of them fitting proves nothing.</param>
public sealed record MatchRequest(PlaceDescription Record, IReadOnlyList<MatchCandidate> Candidates, bool Incomplete = false);

/// <param name="Places">Every place within <see cref="MaxMetres"/> of any of the records.</param>
public sealed record AreaMatchRequest(IReadOnlyList<PlaceDescription> Records, IReadOnlyList<MatchCandidate> Places)
{
    public const int MaxMetres = 1_000;
}

public enum MatchOutcome
{
    Same,
    Uncertain,
    New,
}

public sealed record MatchEvidence(string Id, MatchOutcome Verdict, double Metres, double Name, IReadOnlyList<string> Reasons);

public sealed record MatchDecision(MatchOutcome Outcome, string? Id, IReadOnlyList<MatchEvidence> Evidence);

public sealed record ContinuityRequest(PlaceDescription Before, PlaceDescription After);

public sealed record DuplicateRequest(PlaceDescription Place, PlaceDescription Other)
{
    /// <summary>The engine calls no two places further apart one.</summary>
    public const double MaxMetres = 50;
}

public sealed record Judgement(MatchOutcome Outcome, MatchEvidence Evidence);

/// <param name="Now">UTC to the second, see <see cref="EngineTime"/>.</param>
public sealed record ResolveRequest(string Now, SourcePolicy Policy, IReadOnlyList<PlaceClaims> Items);

/// <param name="Weights">How likely a traveller looks for a place of a category, from 0 to 1.</param>
public sealed record SourcePolicy(
    IReadOnlyList<string> Default, IReadOnlyDictionary<string, IReadOnlyList<string>> Attributes, IReadOnlyDictionary<string, double> Weights);

public sealed record PlaceClaims(string Id, IReadOnlyList<EntryClaim> Entries, IReadOnlyList<RecordClaims> Records);

public sealed record EntryClaim(
    string Id,
    string Attribute,
    JsonElement Value,
    bool Pinned,
    string? ValidUntil,
    IReadOnlyDictionary<string, IReadOnlyList<JsonElement>> Known,
    int Rank);

/// <param name="Superseded">Counts only while no other record of its source describes the place.</param>
/// <param name="Notable">The source knows an encyclopedia that has the place.</param>
/// <param name="Articles">In how many languages an encyclopedia has an article about the place, when the source counts them.</param>
public sealed record RecordClaims(
    string Id, string Source, IReadOnlyDictionary<string, JsonElement> Claims, double? Confidence, int Rank, bool Superseded = false, bool Notable = false,
    int Articles = 0);

/// <param name="Prominence">How likely a traveller looks for this very place, from 0 to 1.</param>
public sealed record ResolvedPlace(string Id, IReadOnlyDictionary<string, ResolvedFact> Facts, double Prominence);

public enum FactState
{
    Known,
    Conflicting,
}

public sealed record ResolvedFact(JsonElement Value, FactState State, FactOrigin Origin, IReadOnlyList<FactClaim>? Alternatives);

/// <summary>Exactly one of both: the entry of a person or the record of a source.</summary>
public sealed record FactOrigin(string? Entry, string? Record);

public sealed record FactClaim(JsonElement Value, FactOrigin Origin);

/// <param name="Calendar">Null when nobody knows the holidays at the place.</param>
public sealed record HoursRequest(JsonElement Schedule, string From, string Until, HoursCalendar? Calendar, string? OperatingStatus = null);

/// <param name="SpecialDays">No holidays, but many places have other hours: Christmas Eve.</param>
public sealed record HoursCalendar(IReadOnlyList<string> Holidays, IReadOnlyList<string> SpecialDays);

public sealed record HoursAnswer(bool HolidaysKnown, IReadOnlyList<HoursDay> Days);

public sealed record HoursDay(string Date, string Status, string Reason, IReadOnlyList<HoursInterval> Intervals, string? Note);

public sealed record HoursInterval(string From, string Until, string? LastAdmission, bool UntilNextDay, bool LastAdmissionNextDay);

/// <param name="Names">One for each search key of the text.</param>
/// <param name="Splits">The ways to read the text as the name of a place and its address that are worth asking for.</param>
/// <param name="Kinds">The ways to read it as a kind of place and where to look for it. Only the host knows the kinds.</param>
public sealed record TextQuery(
    IReadOnlyList<AskedText> Names, IReadOnlyList<TextSplit> Splits, IReadOnlyList<KindSplit> Kinds, LandmarkRule Landmarks);

/// <param name="Lookup">What the index looks for: everything similar to this.</param>
public sealed record AskedText(string Text, string Lookup);

/// <param name="Name">A search key.</param>
/// <param name="Address">As it was written.</param>
/// <param name="Landmark">The search keys of a landmark, when the address is one.</param>
public sealed record TextSplit(AskedText Name, AskedText Address, IReadOnlyList<string> Landmark);

/// <param name="Kind">The search keys of the kind.</param>
/// <param name="Address">As it was written. Null for a whole city: every place there has it.</param>
/// <param name="Landmark">The search keys of a landmark or a district to look around.</param>
/// <param name="Metres">How far around it.</param>
public sealed record KindSplit(IReadOnlyList<string> Kind, AskedText? Address, IReadOnlyList<string> Landmark, double Metres);

/// <summary>Which places are landmarks. A business that may move is none, however well it is known.</summary>
/// <param name="Prominence">The least prominence.</param>
/// <param name="Metres">Up to here a place is at a landmark.</param>
public sealed record LandmarkRule(double Prominence, double Metres);

/// <param name="Landmarks">The landmarks and districts that a part of the query names.</param>
public sealed record RankRequest(
    IReadOnlyList<string> Query, IReadOnlyList<Landmark> Landmarks, IReadOnlyList<RankKind> Kinds, IReadOnlyList<RankCandidate> Candidates, int Limit);

/// <summary>A <see cref="KindSplit"/> whose kind the host knows.</summary>
public sealed record RankKind(string? Address, IReadOnlyList<string> Landmark, double Metres);

/// <param name="Key">The part of the query.</param>
public sealed record Landmark(string Key, double Lat, double Lon);

/// <param name="Keys">The search keys of all names.</param>
/// <param name="Name">What the place is called first.</param>
/// <param name="Address">Street, postcode and town, as the place has them.</param>
/// <param name="Named">The query is the name of its category.</param>
/// <param name="Kinds">Which of the kinds of the request it is, by their position there.</param>
public sealed record RankCandidate(
    string Id, IReadOnlyList<string> Keys, string Name, string Address, GeoPosition Position, bool Named, IReadOnlyList<int> Kinds, double Prominence, double? Metres);

public sealed record RankedCandidate(string Id, double Score);

public static class EngineTime
{
    /// <summary>The engine compares times as text, so every time it gets has this one form.</summary>
    public static string Format(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
}
