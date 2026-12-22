using System.Text.Json.Serialization;

namespace Gkp.Import;

/// <summary>Opening hours in the form the engine of the catalog evaluates. A day no rule covers is unknown there, not closed.</summary>
internal sealed record Schedule(
    [property: JsonPropertyName("weekly")] IReadOnlyList<WeeklyRule> Weekly,
    [property: JsonPropertyName("exceptions")] IReadOnlyList<ExceptionRule> Exceptions,
    [property: JsonPropertyName("publicHolidays")] string? PublicHolidays);

/// <param name="Intervals">None means closed.</param>
/// <param name="Season">A rule with a season goes before one without.</param>
internal sealed record WeeklyRule(
    [property: JsonPropertyName("days")] IReadOnlyList<string> Days,
    [property: JsonPropertyName("intervals")] IReadOnlyList<Interval> Intervals,
    [property: JsonPropertyName("season")] Season? Season);

/// <summary>First and last day as <c>MM-DD</c>. May pass the turn of the year.</summary>
internal sealed record Season(
    [property: JsonPropertyName("from")] string From,
    [property: JsonPropertyName("until")] string Until);

/// <summary>An end not after the start is on the next day.</summary>
internal sealed record Interval(
    [property: JsonPropertyName("from")] string From,
    [property: JsonPropertyName("until")] string Until);

internal sealed record ExceptionRule(
    [property: JsonPropertyName("from")] string From,
    [property: JsonPropertyName("until")] string Until,
    [property: JsonPropertyName("intervals")] IReadOnlyList<Interval> Intervals);
