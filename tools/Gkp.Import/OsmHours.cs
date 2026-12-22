using System.Globalization;

namespace Gkp.Import;

/// <summary>
/// Translates <c>opening_hours</c> of OpenStreetMap into a schedule. Whatever is not understood completely, or can be
/// read in two ways, stays unknown.
/// </summary>
/// <remarks>
/// The rules are applied in their order to every weekday of every day of a year, and the schedule is made from the
/// result. So the order and the precedence of the rules of OpenStreetMap hold, whatever those of the schedule are.
/// Hours past midnight belong to the day they start on: "Sa 20:00-02:00; Su off" ends on Sunday at 02:00.
/// </remarks>
internal sealed class OsmHours
{
    /// <summary>The engine takes no more.</summary>
    private const int MaxRules = 100;

    private static readonly string[] WeekdayKeys = ["mo", "tu", "we", "th", "fr", "sa", "su"];

    /// <summary>The days of a leap year. One stands for all when no rule has a season.</summary>
    private readonly int _daysInYear;

    private readonly Cell?[,] _days;

    private readonly Cell?[] _holidays;

    private readonly List<ExceptionRule> _exceptions = [];

    /// <summary>A later rule for weekdays also covers a holiday an earlier rule names. Which one is meant is not clear.</summary>
    private bool _holidaysUnclear;

    private OsmHours(bool hasSeasons)
    {
        _daysInYear = hasSeasons ? 366 : 1;
        _days = new Cell?[_daysInYear, 7];
        _holidays = new Cell?[_daysInYear];
    }

    /// <param name="Hours">None means closed.</param>
    /// <param name="Rules">The rules the hours come from.</param>
    private sealed record Cell(IReadOnlyList<Span> Hours, IReadOnlyList<OsmHoursRule> Rules);

    /// <exception cref="NotUnderstoodException">The statement stays unknown.</exception>
    internal static Schedule Translate(string text)
    {
        var rules = OsmHoursParser.Parse(text);
        RefuseUnclearOrder(rules);
        var hours = new OsmHours(rules.Any(rule => rule.Seasons is not null));
        foreach (var rule in rules)
        {
            if (rule.Dates is null)
            {
                hours.Apply(rule);
            }
            else
            {
                hours.AddExceptions(rule);
            }
        }

        hours.RefuseContradictions(rules);
        return hours.ToSchedule();
    }

    private static void RefuseUnclearOrder(IReadOnlyList<OsmHoursRule> rules)
    {
        var (season, date) = (false, false);
        foreach (var rule in rules)
        {
            if (date && rule.Dates is null)
            {
                throw new NotUnderstoodException("a general rule after one for a date");
            }

            // "Apr-Oct Mo-Fr 09:00-18:00; Sa 10:00-14:00": all Saturdays, or only those of the season?
            if (season && rule is { Seasons: null, Dates: null, Weekdays.Count: > 0, Hours.Count: > 0 })
            {
                throw new NotUnderstoodException("a general rule after a season");
            }

            date |= rule.Dates is not null;
            season |= rule is { Seasons: not null, Hours.Count: > 0 };
        }
    }

    private void Apply(OsmHoursRule rule)
    {
        for (var day = 0; day < _daysInYear; day++)
        {
            if (rule.Seasons is not null && !rule.Seasons.Any(season => season.Contain(day)))
            {
                continue;
            }

            for (var weekday = 0; weekday < 7; weekday++)
            {
                if (rule.Weekdays?.Contains(weekday) ?? true)
                {
                    _days[day, weekday] = Combine(_days[day, weekday], rule);
                }
            }

            if (rule.Holidays)
            {
                _holidays[day] = Combine(_holidays[day], rule);
            }
            else if (_holidays[day] is { } known && !known.Hours.SequenceEqual(rule.Hours))
            {
                _holidaysUnclear = true;
            }
        }
    }

    private static Cell Combine(Cell? before, OsmHoursRule rule)
    {
        if (before is null || before.Hours.Count == 0 || rule.Hours.Count == 0)
        {
            return new Cell(rule.Hours, [rule]);
        }

        var overlap = before.Hours.Any(a => rule.Hours.Any(b => a.From < b.Until && b.From < a.Until));
        if (!rule.Adds)
        {
            // "Mo-Fr 09:00-12:00; Mo 14:00-18:00" says that Monday morning is closed. Often it is not meant that way.
            return overlap ? new Cell(rule.Hours, [rule]) : throw new NotUnderstoodException("later hours replace others");
        }

        // "Mo-Fr 09:00-18:00, Fr 09:00-16:00" says that Friday ends at 18:00. It is hardly meant that way.
        var union = OsmHoursParser.Merge(before.Hours.Concat(rule.Hours));
        return !overlap || union.SequenceEqual(rule.Hours)
            ? new Cell(union, [.. before.Rules, rule])
            : throw new NotUnderstoodException("additional hours overlap others");
    }

    private void AddExceptions(OsmHoursRule rule)
    {
        if (rule.Weekdays is not null)
        {
            throw new NotUnderstoodException("weekdays of a certain year");
        }

        if (rule.Adds && rule.Hours.Count > 0)
        {
            throw new NotUnderstoodException("additional hours on a date");
        }

        _exceptions.AddRange(rule.Dates!.Select(dates => new ExceptionRule(Text(dates.From), Text(dates.Until), ToIntervals(rule.Hours))));
    }

    private void RefuseContradictions(IReadOnlyList<OsmHoursRule> rules)
    {
        var days = _days.Cast<Cell?>().OfType<Cell>().ToList();
        var used = days.Concat(_holidays.OfType<Cell>()).SelectMany(cell => cell.Rules).ToHashSet<OsmHoursRule>(ReferenceEqualityComparer.Instance);
        if (rules.Any(rule => rule.Dates is null && !used.Contains(rule)))
        {
            throw new NotUnderstoodException("a rule without effect");
        }

        // "Su off" alone says when it is closed, but not when it is open. "off" alone says all.
        if (days.TrueForAll(cell => cell.Hours.Count == 0)
            && rules is not [{ Seasons: null, Dates: null, Weekdays: null }])
        {
            throw new NotUnderstoodException("no regular hours");
        }
    }

    private Schedule ToSchedule()
    {
        // A day the statement does not name is closed: here everything else of it was understood.
        var weeks = Enumerable.Range(0, _daysInYear)
            .Select(day => Enumerable.Range(0, 7).Select(weekday => _days[day, weekday]?.Hours ?? []).ToArray())
            .ToArray();
        var keys = Array.ConvertAll(weeks, week => string.Join('|', week.Select(Key)));
        var regular = keys.CountBy(key => key).MaxBy(count => count.Value).Key;

        var weekly = ToRules(weeks[Array.IndexOf(keys, regular)], null).ToList();
        for (var day = 0; day < _daysInYear; day++)
        {
            // Only where a season starts.
            if (keys[day] == regular || keys[day] == keys[(day + _daysInYear - 1) % _daysInYear])
            {
                continue;
            }

            // It may pass the turn of the year.
            var end = day;
            while (keys[(end + 1) % _daysInYear] == keys[day])
            {
                end = (end + 1) % _daysInYear;
            }

            weekly.AddRange(ToRules(weeks[day], new Season(MonthDay(day), MonthDay(end))));
        }

        return weekly.Count + _exceptions.Count <= MaxRules
            ? new Schedule(weekly, _exceptions, PublicHolidays(weeks))
            : throw new NotUnderstoodException("too many rules");
    }

    /// <summary>A schedule only knows "closed" and "as on any other day". Everything else is null, and so unknown.</summary>
    private string? PublicHolidays(IReadOnlyList<Span>[][] weeks)
    {
        if (_holidaysUnclear || Array.TrueForAll(_holidays, cell => cell is null))
        {
            return null;
        }

        var days = weeks.Zip(_holidays, (week, cell) => (Week: week, Holiday: cell?.Hours)).ToList();
        return days.TrueForAll(day => day.Holiday?.Count == 0 || (day.Holiday is null && day.Week.All(hours => hours.Count == 0))) ? "closed"
            : days.TrueForAll(day => day.Week.All(hours => hours.SequenceEqual(day.Holiday ?? []))) ? "regular"
            : null;
    }

    private static IEnumerable<WeeklyRule> ToRules(IReadOnlyList<Span>[] week, Season? season) =>
        week.Zip(WeekdayKeys, (hours, weekday) => (Hours: hours, Weekday: weekday))
            .GroupBy(day => Key(day.Hours))
            .Select(days => new WeeklyRule([.. days.Select(day => day.Weekday)], ToIntervals(days.First().Hours), season));

    private static string Key(IReadOnlyList<Span> hours) => string.Join(',', hours.Select(span => $"{span.From}-{span.Until}"));

    private static IReadOnlyList<Interval> ToIntervals(IReadOnlyList<Span> hours) =>
        [.. hours.Select(span => new Interval(Time(span.From), Time(span.Until > OsmHoursParser.Day ? span.Until - OsmHoursParser.Day : span.Until)))];

    private static string Time(int minutes) => string.Create(CultureInfo.InvariantCulture, $"{minutes / 60:00}:{minutes % 60:00}");

    private static string MonthDay(int day) => new DateOnly(2024, 1, 1).AddDays(day).ToString("MM-dd", CultureInfo.InvariantCulture);

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
