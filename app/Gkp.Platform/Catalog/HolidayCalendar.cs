namespace Gkp.Platform.Catalog;

/// <summary>The days on which the hours of a normal week say little.</summary>
internal static class HolidayCalendar
{
    /// <summary>The public holidays at places in a time zone. Null for a zone nobody has listed them for.</summary>
    public static IReadOnlyList<DateOnly>? Holidays(string zone, DateOnly from, DateOnly until)
    {
        Func<int, IEnumerable<DateOnly>>? holidays = zone switch
        {
            "Europe/Vienna" => Austria,
            "Europe/London" => England,
            _ => null,
        };
        return holidays is null ? null : Between(holidays, from, until);
    }

    /// <summary>Whether somebody has listed the holidays at places in a time zone.</summary>
    public static bool Knows(string zone) => Holidays(zone, default, default) is not null;

    /// <summary>Christmas Eve and New Year's Eve, which are no holidays.</summary>
    public static IReadOnlyList<DateOnly> SpecialDays(DateOnly from, DateOnly until) => Between(year => [new(year, 12, 24), new(year, 12, 31)], from, until);

    private static DateOnly[] Between(Func<int, IEnumerable<DateOnly>> days, DateOnly from, DateOnly until) =>
        [.. Enumerable.Range(from.Year, until.Year - from.Year + 1).SelectMany(days).Where(day => day >= from && day <= until).Distinct().Order()];

    private static IEnumerable<DateOnly> Austria(int year)
    {
        var easter = EasterSunday(year);
        return
        [
            new(year, 1, 1), new(year, 1, 6), easter.AddDays(1), new(year, 5, 1), easter.AddDays(39), easter.AddDays(50), easter.AddDays(60),
            new(year, 8, 15), new(year, 10, 26), new(year, 11, 1), new(year, 12, 8), new(year, 12, 25), new(year, 12, 26),
        ];
    }

    /// <summary>Of England and Wales. Scotland and Northern Ireland share most of them.</summary>
    private static IEnumerable<DateOnly> England(int year)
    {
        var easter = EasterSunday(year);
        // A holiday on a weekend is kept, and made up for on the next working day.
        var newYear = new DateOnly(year, 1, 1);
        yield return newYear;
        yield return newYear.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? MondayUntil(newYear.AddDays(7)) : newYear;
        yield return easter.AddDays(-2);
        yield return easter.AddDays(1);
        yield return MondayUntil(new(year, 5, 7));
        yield return MondayUntil(new(year, 5, 31));
        yield return MondayUntil(new(year, 8, 31));
        foreach (var christmas in new DateOnly[] { new(year, 12, 25), new(year, 12, 26) })
        {
            yield return christmas;
            yield return christmas.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? christmas.AddDays(2) : christmas;
        }
    }

    /// <summary>The last Monday that is not after a day.</summary>
    private static DateOnly MondayUntil(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    /// <summary>The anonymous Gregorian algorithm.</summary>
    private static DateOnly EasterSunday(int year)
    {
        var (golden, century, rest) = (year % 19, year / 100, year % 100);
        var epact = ((19 * golden) + century - (century / 4) - ((century - ((century + 8) / 25) + 1) / 3) + 15) % 30;
        var weekday = (32 + (2 * (century % 4)) + (2 * (rest / 4)) - epact - (rest % 4)) % 7;
        var correction = (golden + (11 * epact) + (22 * weekday)) / 451;
        var day = epact + weekday - (7 * correction) + 114;
        return new(year, day / 31, (day % 31) + 1);
    }
}
