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
/// <param name="Surveyed">Sources whose people look at the place, so that a place they have is where they say.</param>
public sealed record SourcePolicy(
    IReadOnlyList<string> Default, IReadOnlyDictionary<string, IReadOnlyList<string>> Attributes, IReadOnlyDictionary<string, double> Weights,
    IReadOnlyList<string> Surveyed);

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
/// <param name="Confirmed">Somebody who knows says where it is. Otherwise its position may be doubtful, see <see cref="DoubtRequest"/>.</param>
public sealed record ResolvedPlace(string Id, IReadOnlyDictionary<string, ResolvedFact> Facts, double Prominence, bool Confirmed);

/// <summary>A place whose position nobody confirmed.</summary>
/// <param name="Group">The broad kind. Null when nobody knows it.</param>
/// <param name="Described">More is known than what the place is called, what it is and where.</param>
/// <param name="Namesakes">The confirmed places with the same name, see <see cref="CatalogEngine.Called"/>.</param>
public sealed record DoubtRequest(
    GeoPosition Position, string? Group, bool Spacious, string? Street, bool Described, PostcodeArea? Postcode, IReadOnlyList<DoubtNamesake> Namesakes);

/// <summary>Where the places with a postcode are.</summary>
/// <param name="Lat">Of the middle, as the longitude.</param>
/// <param name="Metres">Half of the places are closer to the middle than this.</param>
public sealed record PostcodeArea(double Lat, double Lon, double Metres, int Places);

public sealed record DoubtNamesake(double Lat, double Lon, string? Group, bool Spacious);

/// <summary>Why a position may well be wrong.</summary>
public enum PositionDoubt
{
    /// <summary>The address is somewhere else.</summary>
    Address,

    /// <summary>Nothing but the name is known.</summary>
    OnlyName,

    /// <summary>The place of this name is somewhere else, and nothing says that this is another one.</summary>
    Namesake,
}

/// <param name="Towns">Those the place may be in.</param>
public sealed record CalledRequest(IReadOnlyList<string> Names, IReadOnlyList<string> Towns);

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

/// <param name="At">Local date and time such as <c>2026-12-26T18:00</c>.</param>
/// <param name="Calendar">From <see cref="DaysBefore"/> the moment until <see cref="DaysAfter"/> it. Null when nobody knows the holidays at the place.</param>
public sealed record OpeningRequest(JsonElement Schedule, string At, HoursCalendar? Calendar, string? OperatingStatus = null)
{
    /// <summary>A night may have started the day before.</summary>
    public const int DaysBefore = 1;

    /// <summary>So far the engine looks for the end of the state.</summary>
    public const int DaysAfter = 7;
}

/// <param name="Status"><c>open</c>, <c>closed</c> or <c>unknown</c>.</param>
/// <param name="ChangesAt">When an open place closes or a closed one opens. Null when nobody can say.</param>
public sealed record Opening(string Status, string? ChangesAt);

/// <param name="SpecialDays">No holidays, but many places have other hours: Christmas Eve.</param>
public sealed record HoursCalendar(IReadOnlyList<string> Holidays, IReadOnlyList<string> SpecialDays);

public sealed record HoursAnswer(bool HolidaysKnown, IReadOnlyList<HoursDay> Days);

public sealed record HoursDay(string Date, string Status, string Reason, IReadOnlyList<HoursInterval> Intervals, string? Note);

public sealed record HoursInterval(string From, string Until, string? LastAdmission, bool UntilNextDay, bool LastAdmissionNextDay);

/// <param name="Names">One for each search key of the text.</param>
/// <param name="Splits">The ways to read the text as the name of a place and its address that are worth asking for.</param>
/// <param name="Kinds">The ways to read it as a kind of place and where to look for it. Only the host knows the kinds.</param>
/// <param name="Address">Null when the text has neither the number of a house nor a postcode of a few.</param>
public sealed record TextQuery(
    IReadOnlyList<AskedText> Names, IReadOnlyList<TextSplit> Splits, IReadOnlyList<KindSplit> Kinds, AskedAddress? Address, LandmarkRule Landmarks);

/// <param name="Text">The whole text. The more of it an address has, the better it is.</param>
/// <param name="Doors">Numbers of houses, each with the words next to it.</param>
/// <param name="Postcode">One that stands for a few houses, with its gap.</param>
public sealed record AskedAddress(string Text, IReadOnlyList<string> Doors, string? Postcode);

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
/// <param name="Address">The text of an <see cref="AskedAddress"/>.</param>
public sealed record RankRequest(
    IReadOnlyList<string> Query, IReadOnlyList<Landmark> Landmarks, IReadOnlyList<RankKind> Kinds, string? Address, IReadOnlyList<RankCandidate> Candidates,
    int Limit);

/// <summary>A <see cref="KindSplit"/> whose kind the host knows.</summary>
public sealed record RankKind(string? Address, IReadOnlyList<string> Landmark, double Metres);

/// <param name="Key">The part of the query.</param>
public sealed record Landmark(string Key, double Lat, double Lon);

/// <param name="Keys">The search keys of all names.</param>
/// <param name="Name">What the place is called first.</param>
/// <param name="Address">Street, postcode and town, as the place has them.</param>
/// <param name="Street">The street alone, with the number of the house.</param>
/// <param name="Named">The query is the name of its category.</param>
/// <param name="Kinds">Which of the kinds of the request it is, by their position there.</param>
/// <param name="Doubtful">It may well be somewhere else, so it comes after all others.</param>
public sealed record RankCandidate(
    string Id, IReadOnlyList<string> Keys, string Name, string Address, string Street, GeoPosition Position, bool Named, IReadOnlyList<int> Kinds, double Prominence,
    double? Metres, bool Doubtful);

/// <param name="AtAddress">It is in the house that the text has the address of.</param>
public sealed record RankedCandidate(string Id, double Score, bool AtAddress);

public static class EngineTime
{
    /// <summary>The engine compares times as text, so every time it gets has this one form.</summary>
    public static string Format(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
}
