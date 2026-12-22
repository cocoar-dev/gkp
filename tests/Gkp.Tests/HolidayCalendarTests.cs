using System.Globalization;
using Gkp.Platform.Catalog;

namespace Gkp.Tests;

public sealed class HolidayCalendarTests
{
    [Theory]
    [InlineData("Europe/Vienna", 2027, "01-01 01-06 03-29 05-01 05-06 05-17 05-27 08-15 10-26 11-01 12-08 12-25 12-26")]
    // Christmas is on a weekend, so the two days after it are free too.
    [InlineData("Europe/London", 2027, "01-01 03-26 03-29 05-03 05-31 08-30 12-25 12-26 12-27 12-28")]
    [InlineData("Europe/London", 2028, "01-01 01-03 04-14 04-17 05-01 05-29 08-28 12-25 12-26")]
    public void Lists_the_holidays_of_a_year(string zone, int year, string expected)
    {
        var holidays = HolidayCalendar.Holidays(zone, new(year, 1, 1), new(year, 12, 31))!;

        Assert.Equal(expected.Split(' '), holidays.Select(day => day.ToString("MM-dd", CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void A_journey_may_pass_the_turn_of_the_year()
    {
        var (from, until) = (new DateOnly(2026, 12, 26), new DateOnly(2027, 1, 1));

        Assert.Equal([new(2026, 12, 26), new(2026, 12, 28), new(2027, 1, 1)], HolidayCalendar.Holidays("Europe/London", from, until)!);
        Assert.Equal([new(2026, 12, 31)], HolidayCalendar.SpecialDays(from, until));
        Assert.Null(HolidayCalendar.Holidays("Europe/Lisbon", from, until));
    }
}
