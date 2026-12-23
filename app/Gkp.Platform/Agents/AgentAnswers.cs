using System.ComponentModel;
using Gkp.Platform.Api;

namespace Gkp.Platform.Agents;

// What the tools answer. Written for a model that reads it: no internal fields, and everything it must not overlook as a sentence in
// the notes, because many clients do not show it the descriptions of the fields.

internal sealed record FoundPlaces(
    [property: Description("The best hits first.")] IReadOnlyList<FoundPlace> Places,
    [property: Description("Whether more places match than are given here.")] bool Truncated,
    [property: Description("Whether the catalog knows the area of the search. 'unknown' when the search named none.")] Coverage Coverage,
    [property: Description("What to consider before using the answer.")] IReadOnlyList<string> Notes,
    [property: Description("Where the data are from. Name them when you pass data on.")] IReadOnlyList<Credit> Sources);

internal sealed record FoundPlace(
    [property: Description("For get_place and get_opening_hours.")] Guid Id,
    string Name,
    [property: Description("One of list_categories.")] string Category,
    Address? Address,
    Position Position,
    [property: Description("True when the place may well be somewhere else.")] bool? PositionDoubtful,
    [property: Description("Distance to the point of the search.")] double? DistanceMetres,
    [property: Description("By language.")] LocalizedText? ShortDescription,
    [property: Description("Only given when the place is known to be closed for a time or for good.")] OperatingStatus? Closed,
    [property: Description(Moments.Opening)] Opening? Opening);

internal static class Moments
{
    public const string Opening = """
        Only given when asked for with 'at' or 'opening'. The status is 'open', 'closed' or 'unknown', which does not mean closed, at the local time 'at'.
        'changesAt' is when an open place closes or a closed one opens; it is missing when nobody can say or when that is not within 7 days.
        """;
}

internal sealed record PlaceDetails
{
    [Description("Differs from the id you asked for when that place was merged into this one.")]
    public required Guid Id { get; init; }
    public required string Name { get; init; }

    [Description("Other names of the place.")]
    public IReadOnlyList<string>? Aliases { get; init; }

    [Description("One of list_categories.")]
    public required string Category { get; init; }

    [Description("What it is besides its category. A note says more about it, by language.")]
    public IReadOnlyList<Feature>? Features { get; init; }
    public Address? Address { get; init; }
    public required Position Position { get; init; }

    [Description("True when the place may well be somewhere else.")]
    public bool? PositionDoubtful { get; init; }
    public string? TimeZone { get; init; }

    [Description("Whether the business exists and operates, not whether it is open now.")]
    public required OperatingStatus OperatingStatus { get; init; }

    [Description("Whether get_opening_hours knows when it is open.")]
    public required bool OpeningHoursKnown { get; init; }

    [Description("How long a visit takes.")]
    public int? VisitMinutes { get; init; }

    [Description("By language.")]
    public LocalizedText? ShortDescription { get; init; }
    public string? Description { get; init; }
    public string? Website { get; init; }
    public string? Phone { get; init; }
    public string? Email { get; init; }

    [Description("Whoever shows it has to name its author and its license next to it.")]
    public PlaceImage? Image { get; init; }

    [Description("What nobody knows about the place.")]
    public required IReadOnlyList<string> Unknown { get; init; }

    [Description("What the sources contradict each other about. The answer has the most likely value.")]
    public required IReadOnlyList<string> Contradictory { get; init; }

    [Description("What to consider before using the answer.")]
    public required IReadOnlyList<string> Notes { get; init; }

    [Description("Where the data are from. Name them when you pass data on.")]
    public required IReadOnlyList<Credit> Sources { get; init; }
}

internal sealed record PlaceImage(
    string Url,
    [property: Description("The page of the file.")] string Page,
    [property: Description("Missing when the license does not ask for it.")] string? Author,
    string License,
    string? LicenseUrl);

internal sealed record PlaceHours(
    Guid Id,
    [property: Description("Whether the catalog has opening hours of the place at all.")] bool Known,
    [property: Description("All times are local to it.")] string? TimeZone,
    [property: Description(Moments.Opening)] Opening? Opening,
    IReadOnlyList<PlaceDay> Days,
    [property: Description("What to consider before using the answer.")] IReadOnlyList<string> Notes,
    [property: Description("Where the hours are from. Name it when you pass them on.")] Credit? Source);

internal sealed record PlaceDay(
    DateOnly Date,
    DayOfWeek Weekday,
    [property: Description("'open', 'closed' or 'unknown', which does not mean closed.")] string Status,
    [property: Description("Why, such as 'weekly', 'holiday' or 'permanently_closed'.")] string Reason,
    [property: Description("Local times as HH:mm.")] IReadOnlyList<HoursInterval> Hours,
    string? Note);

internal sealed record KnownCategories(
    [property: Description("Each group and each category can be the 'category' of search_places.")] IReadOnlyList<KnownGroup> Groups,
    [property: Description("Each can be the 'feature' of search_places.")] IReadOnlyList<KnownKind> Features);

internal sealed record KnownGroup(string Key, LocalizedText Name, IReadOnlyList<KnownKind> Categories);

internal sealed record KnownKind(string Key, LocalizedText Name);

internal sealed record KnownRegions(
    IReadOnlyList<KnownRegion> Regions,
    [property: Description("What to consider before using the answer.")] IReadOnlyList<string> Notes,
    [property: Description("Every source the catalog can have data from.")] IReadOnlyList<Credit> Sources);

internal sealed record KnownRegion(
    string Region,
    [property: Description("One of the sources.")] string Source,
    [property: Description("The version of the source.")] string Release,
    DateOnly RetrievedOn,
    int AgeDays,
    [property: Description("How many records the source has there.")] int Records,
    Bounds Bounds);

internal sealed record Bounds(double West, double South, double East, double North);

internal sealed record Credit(
    string Name,
    [property: Description("Missing for what people entered into the catalog themselves.")] string? License,
    string? LicenseUrl,
    [property: Description("How the source wants to be named.")] string? Attribution);
