using System.Globalization;
using System.Text.RegularExpressions;

namespace Gkp.Import;

/// <summary>The statement cannot be translated without guessing. The message names the kind of statement, for the count.</summary>
internal sealed class NotUnderstoodException(string reason) : Exception(reason);

/// <summary>Minutes since midnight. The end is after the start and may be on the next day.</summary>
internal readonly record struct Span(int From, int Until);

/// <summary>Days of every year, counted in a leap year from 0 to 365. The end may be before the start.</summary>
internal readonly record struct DaysOfYear(int From, int Until)
{
    internal bool Contain(int day) => From <= Until ? day >= From && day <= Until : day >= From || day <= Until;
}

internal readonly record struct Dates(DateOnly From, DateOnly Until);

/// <summary>One rule of a statement in the language of <c>opening_hours</c>.</summary>
/// <param name="Adds">Separated by a comma: adds to the rules before instead of replacing them.</param>
/// <param name="Seasons">The days of every year it is limited to. Null without a limit.</param>
/// <param name="Dates">The days of certain years it is limited to. Null without a limit.</param>
/// <param name="Weekdays">From 0 for Monday. Null when it names no days at all.</param>
/// <param name="Holidays">Whether it names public holidays.</param>
/// <param name="Hours">None means closed.</param>
internal sealed record OsmHoursRule(
    bool Adds,
    IReadOnlyList<DaysOfYear>? Seasons,
    IReadOnlyList<Dates>? Dates,
    IReadOnlySet<int>? Weekdays,
    bool Holidays,
    IReadOnlyList<Span> Hours);

/// <summary>
/// Reads the part of the language a schedule can express
/// (https://wiki.openstreetmap.org/wiki/Key:opening_hours/specification) and refuses the rest.
/// </summary>
internal sealed partial class OsmHoursParser
{
    internal const int Day = 24 * 60;

    /// <summary>The longest value OpenStreetMap stores. One of this length may have been cut off.</summary>
    private const int MaxLength = 255;

    private const string PublicHoliday = "ph";

    private static readonly string[][] WeekdayNames =
    [
        ["mo", "mon", "monday"], ["tu", "tue", "tues", "tuesday"], ["we", "wed", "wednesday"], ["th", "thu", "thur", "thurs", "thursday"],
        ["fr", "fri", "friday"], ["sa", "sat", "saturday"], ["su", "sun", "sunday"],
    ];

    private static readonly string[] MonthNames = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    private readonly List<string> _tokens;

    private int _next;

    private OsmHoursParser(List<string> tokens) => _tokens = tokens;

    private string? Current => _next < _tokens.Count ? _tokens[_next] : null;

    /// <exception cref="NotUnderstoodException">The statement says more than a schedule can, or is no statement at all.</exception>
    internal static IReadOnlyList<OsmHoursRule> Parse(string text)
    {
        if (text.Length >= MaxLength)
        {
            throw new NotUnderstoodException("possibly cut off");
        }

        var tokens = Token().Matches(text.Replace('–', '-').Replace('—', '-').ToLowerInvariant()).Select(match => match.Value).ToList();
        foreach (var token in tokens)
        {
            RefuseWhatNoScheduleExpresses(token);
        }

        return new OsmHoursParser(tokens).Rules();
    }

    /// <summary>Sorted, and as one what overlaps or touches.</summary>
    internal static IReadOnlyList<Span> Merge(IEnumerable<Span> hours)
    {
        var merged = new List<Span>();
        foreach (var span in hours.OrderBy(span => span.From))
        {
            if (merged.Count > 0 && span.From <= merged[^1].Until)
            {
                merged[^1] = new Span(merged[^1].From, Math.Max(merged[^1].Until, span.Until));
            }
            else
            {
                merged.Add(span);
            }
        }

        return merged.TrueForAll(span => span.Until - span.From <= Day) ? merged : throw new NotUnderstoodException("impossible time");
    }

    private static void RefuseWhatNoScheduleExpresses(string token)
    {
        var reason = token switch
        {
            ['"', ..] => "comment",
            "||" => "fallback",
            "+" => "open end",
            "[" => "certain weekdays of a month",
            "sunrise" or "sunset" or "dawn" or "dusk" => "sunrise or sunset",
            "week" => "calendar weeks",
            "sh" => "school holidays",
            "easter" => "easter",
            "unknown" => "unknown",
            _ => null,
        };
        if (reason is not null)
        {
            throw new NotUnderstoodException(reason);
        }
    }

    private List<OsmHoursRule> Rules()
    {
        var rules = new List<OsmHoursRule>();
        while (Current is not null)
        {
            if (Take(";"))
            {
                continue;
            }

            rules.Add(Rule(adds: false));
            while (Take(","))
            {
                rules.Add(Rule(adds: true));
            }

            if (Current is not (null or ";"))
            {
                throw Unreadable();
            }
        }

        return rules.Count > 0 ? rules : throw Unreadable();
    }

    private OsmHoursRule Rule(bool adds)
    {
        if (Take("24/7"))
        {
            return new OsmHoursRule(adds, null, null, null, true, [new Span(0, Day)]);
        }

        var (seasons, dates) = DateRanges();
        var (weekdays, holidays) = Days();
        if (Take("off") || Take("closed"))
        {
            return new OsmHoursRule(adds, seasons, dates, weekdays, holidays, []);
        }

        var hours = new List<Span> { Hours() };
        while (Current is "," && _next + 1 < _tokens.Count && IsTime(_tokens[_next + 1]))
        {
            _next++;
            hours.Add(Hours());
        }

        Take("open");
        return new OsmHoursRule(adds, seasons, dates, weekdays, holidays, Merge(hours));
    }

    private Span Hours()
    {
        var from = Time();
        if (!Take("-"))
        {
            throw Unreadable();
        }

        var until = Time();

        // An end before the start is on the next day, just as 26:00 is.
        if (until < from)
        {
            until += Day;
        }

        if (from >= Day || until <= from || until - from > Day)
        {
            throw new NotUnderstoodException("impossible time");
        }

        // "Sa 21:00-18:00" was meant to start at 09:00. No evening lasts until the next afternoon.
        return from >= Day / 2 && until > Day + (Day / 2) ? throw new NotUnderstoodException("implausible night") : new Span(from, until);
    }

    private int Time()
    {
        if (Current is not { } token || !IsTime(token))
        {
            throw Unreadable();
        }

        _next++;
        var parts = token.Split(':');
        var (hours, minutes) = (Number(parts[0]), Number(parts[1]));
        return minutes < 60 && (hours * 60) + minutes <= 2 * Day ? (hours * 60) + minutes : throw new NotUnderstoodException("impossible time");
    }

    private (IReadOnlySet<int>? Weekdays, bool Holidays) Days()
    {
        if (Current != PublicHoliday && Weekday(Current) is null)
        {
            return (null, false);
        }

        var weekdays = new HashSet<int>();
        var holidays = false;
        do
        {
            if (Take(PublicHoliday))
            {
                holidays = true;
                continue;
            }

            var from = TakeWeekday();
            var until = Take("-") ? TakeWeekday() : from;
            for (var day = from; day != until; day = (day + 1) % 7)
            {
                weekdays.Add(day);
            }

            weekdays.Add(until);
        }
        while (Take(","));

        Take(":");
        return (weekdays, holidays);
    }

    private (IReadOnlyList<DaysOfYear>? Seasons, IReadOnlyList<Dates>? Dates) DateRanges()
    {
        if (!StartsDate())
        {
            return (null, null);
        }

        var seasons = new List<DaysOfYear>();
        var dates = new List<Dates>();
        Date? before = null;
        do
        {
            // "Dec 24,31" and "Dec 24-26" name the month once.
            var start = before is { Day: not null } && IsDay(Current) ? before.Value with { Day = TakeNumber() } : TakeDate();
            var end = start;
            if (Take("-"))
            {
                var sameMonth = start.Day is not null && IsDay(Current);
                end = sameMonth ? start with { Day = TakeNumber() } : TakeDate();
                if ((start.Day is null) != (end.Day is null) || (start.Year is null && end.Year is not null) || (sameMonth && end.Day < start.Day))
                {
                    throw Unreadable();
                }

                end = end with { Year = end.Year ?? start.Year };
            }

            var (from, until) = (start.First(), end.Last());
            if (start.Year is null)
            {
                seasons.Add(new DaysOfYear(from.DayOfYear - 1, until.DayOfYear - 1));
            }
            else
            {
                dates.Add(until >= from ? new Dates(from, until) : throw Unreadable());
            }

            before = end;
        }
        while (Take(","));

        // Whether a year holds for the whole list is not said.
        if (seasons.Count > 0 && dates.Count > 0)
        {
            throw Unreadable();
        }

        Take(":");
        return seasons.Count > 0 ? (seasons, null) : (null, dates);
    }

    private readonly record struct Date(int? Year, int Month, int? Day)
    {
        // Without a year the days are counted in a leap year.
        private int CountedIn => Year ?? 2024;

        internal DateOnly First() => On(Day ?? 1);

        internal DateOnly Last() => On(Day ?? DateTime.DaysInMonth(CountedIn, Month));

        private DateOnly On(int day) =>
            day >= 1 && day <= DateTime.DaysInMonth(CountedIn, Month)
                ? new DateOnly(CountedIn, Month, day)
                : throw new NotUnderstoodException("impossible date");
    }

    private bool StartsDate() => IsYear(Current) || Month(Current) is not null;

    private Date TakeDate()
    {
        int? year = IsYear(Current) ? TakeNumber() : null;
        var month = Month(Current) ?? throw (year is null ? Unreadable() : new NotUnderstoodException("whole years"));
        _next++;
        return new Date(year, month, IsDay(Current) ? TakeNumber() : null);
    }

    private int TakeWeekday()
    {
        var day = Weekday(Current) ?? throw Unreadable();
        _next++;
        return day;
    }

    private int TakeNumber() => Number(_tokens[_next++]);

    private static int? Weekday(string? token) =>
        Array.FindIndex(WeekdayNames, names => names.Contains(token)) is >= 0 and var day ? day : null;

    private static int? Month(string? token) => Array.IndexOf(MonthNames, token) is >= 0 and var month ? month + 1 : null;

    private static bool IsTime(string token) => token.Length > 1 && token.Contains(':', StringComparison.Ordinal);

    private static bool IsYear(string? token) => token is ['2', '0', _, _] && token.All(char.IsAsciiDigit);

    private static bool IsDay(string? token) => token is { Length: 1 or 2 } && token.All(char.IsAsciiDigit);

    private static int Number(string digits) => int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);

    private bool Take(string token)
    {
        if (Current != token)
        {
            return false;
        }

        _next++;
        return true;
    }

    private static NotUnderstoodException Unreadable() => new("other form");

    [GeneratedRegex("""
        "[^"]*"? | 24/7(?!\d) | (?<!\d)[0-9]{1,2}:[0-9]{2}(?!\d) | [0-9]+ | \p{L}+ | \|\| | \S
        """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Token();
}
