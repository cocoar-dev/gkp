namespace Gkp.Platform.Catalog;

/// <summary>The days on which the hours of a normal week say little.</summary>
internal static class HolidayCalendar
{
    /// <summary>The public holidays at places in a time zone. Null for a zone nobody has listed them for.</summary>
    public static IReadOnlyList<DateOnly>? Holidays(string zone, DateOnly from, DateOnly until)
    {
        Func<int, IEnumerable<DateOnly>>? holidays = zone switch
        {
            "America/New_York" => UnitedStates,
            "Atlantic/Reykjavik" => Iceland,
            "Europe/Berlin" or "Europe/Busingen" => Germany,
            "Europe/Copenhagen" => Denmark,
            "Europe/London" => England,
            "Europe/Oslo" or "Arctic/Longyearbyen" => Norway,
            "Europe/Vienna" => Austria,
            _ => null,
        };
        return holidays is null ? null : Between(holidays, from, until);
    }

    /// <summary>Whether somebody has listed the holidays at places in a time zone.</summary>
    public static bool Knows(string zone) => Holidays(zone, default, default) is not null;

    /// <summary>
    /// Christmas Eve and New Year's Eve, which are no holidays, and days that are one only in a part of the zone or only for some.
    /// </summary>
    public static IReadOnlyList<DateOnly> SpecialDays(string zone, DateOnly from, DateOnly until) => Between(
        year => [new(year, 12, 24), new(year, 12, 31), .. zone switch
        {
            "Europe/Berlin" or "Europe/Busingen" => GermanStates(year),
            "Europe/Copenhagen" => [new(year, 6, 5)],
            _ => Array.Empty<DateOnly>(),
        }],
        from, until);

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

    /// <summary>Those of the whole country.</summary>
    private static IEnumerable<DateOnly> Germany(int year)
    {
        var easter = EasterSunday(year);
        return
        [
            new(year, 1, 1), easter.AddDays(-2), easter.AddDays(1), new(year, 5, 1), easter.AddDays(39), easter.AddDays(50), new(year, 10, 3),
            new(year, 12, 25), new(year, 12, 26),
        ];
    }

    /// <summary>
    /// Epiphany, Women's Day, Corpus Christi, the Assumption, Children's Day, Reformation Day, All Saints' Day and the Day of
    /// Repentance, the Wednesday before 23 November.
    /// </summary>
    private static DateOnly[] GermanStates(int year) =>
    [
        new(year, 1, 6), new(year, 3, 8), EasterSunday(year).AddDays(60), new(year, 8, 15), new(year, 9, 20), new(year, 10, 31), new(year, 11, 1),
        Until(DayOfWeek.Wednesday, new(year, 11, 22)),
    ];

    private static IEnumerable<DateOnly> Norway(int year) => [.. Nordic(year), new(year, 5, 1), new(year, 5, 17)];

    private static IEnumerable<DateOnly> Denmark(int year) => Nordic(year);

    /// <summary>With the first day of summer, the Thursday after 18 April, and the day of commerce, the first Monday of August.</summary>
    private static IEnumerable<DateOnly> Iceland(int year) =>
        [.. Nordic(year), Until(DayOfWeek.Thursday, new(year, 4, 25)), new(year, 5, 1), new(year, 6, 17), MondayUntil(new(year, 8, 7))];

    /// <summary>What the countries of the north share.</summary>
    private static DateOnly[] Nordic(int year)
    {
        var easter = EasterSunday(year);
        return
        [
            new(year, 1, 1), easter.AddDays(-3), easter.AddDays(-2), easter, easter.AddDays(1), easter.AddDays(39), easter.AddDays(49), easter.AddDays(50),
            new(year, 12, 25), new(year, 12, 26),
        ];
    }

    /// <summary>Those of the federation.</summary>
    private static IEnumerable<DateOnly> UnitedStates(int year)
    {
        // A holiday on a weekend is kept, and made up for on the nearest working day. That of New Year can be in the year before, and then belongs to it.
        foreach (var day in new DateOnly[] { new(year, 1, 1), new(year, 6, 19), new(year, 7, 4), new(year, 11, 11), new(year, 12, 25) })
        {
            yield return day;
            yield return day.DayOfWeek switch { DayOfWeek.Saturday => day.AddDays(-1), DayOfWeek.Sunday => day.AddDays(1), _ => day };
        }

        if (new DateOnly(year, 12, 31) is { DayOfWeek: DayOfWeek.Friday } last)
        {
            yield return last;
        }

        yield return MondayUntil(new(year, 1, 21));
        yield return MondayUntil(new(year, 2, 21));
        yield return MondayUntil(new(year, 5, 31));
        yield return MondayUntil(new(year, 9, 7));
        yield return MondayUntil(new(year, 10, 14));
        yield return Until(DayOfWeek.Thursday, new(year, 11, 28));
    }

    /// <summary>The last Monday that is not after a day.</summary>
    private static DateOnly MondayUntil(DateOnly day) => Until(DayOfWeek.Monday, day);

    /// <summary>The last day of the week that is not after a day.</summary>
    private static DateOnly Until(DayOfWeek weekday, DateOnly day) => day.AddDays(-(((int)day.DayOfWeek - (int)weekday + 7) % 7));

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
