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
    [InlineData("Europe/Berlin", 2027, "01-01 03-26 03-29 05-01 05-06 05-17 10-03 12-25 12-26")]
    [InlineData("Europe/Copenhagen", 2027, "01-01 03-25 03-26 03-28 03-29 05-06 05-16 05-17 12-25 12-26")]
    [InlineData("Europe/Oslo", 2028, "01-01 04-13 04-14 04-16 04-17 05-01 05-17 05-25 06-04 06-05 12-25 12-26")]
    [InlineData("Atlantic/Reykjavik", 2028, "01-01 04-13 04-14 04-16 04-17 04-20 05-01 05-25 06-04 06-05 06-17 08-07 12-25 12-26")]
    // Independence Day is on a Sunday, Juneteenth and Christmas on a Saturday, and so is the next New Year's Day.
    [InlineData("America/New_York", 2027, "01-01 01-18 02-15 05-31 06-18 06-19 07-04 07-05 09-06 10-11 11-11 11-25 12-24 12-25 12-31")]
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
        Assert.Equal([new(2026, 12, 31)], HolidayCalendar.SpecialDays("Europe/London", from, until));
        Assert.Null(HolidayCalendar.Holidays("Europe/Lisbon", from, until));
    }

    [Fact]
    public void A_holiday_of_some_states_is_a_special_day() =>
        Assert.Equal(
            "01-06 03-08 05-27 08-15 09-20 10-31 11-01 11-17 12-24 12-31".Split(' '),
            HolidayCalendar.SpecialDays("Europe/Berlin", new(2027, 1, 1), new(2027, 12, 31)).Select(day => day.ToString("MM-dd", CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData(28.42, -81.58)]
    [InlineData(64.15, -21.94)]
    [InlineData(78.22, 15.65)]
    [InlineData(69.65, 18.96)]
    [InlineData(55.68, 12.57)]
    [InlineData(54.32, 10.13)]
    [InlineData(48.14, 11.58)]
    public void Knows_the_holidays_at_a_place(double lat, double lon) => Assert.True(HolidayCalendar.Knows(PlaceTime.Zone(new(lat, lon))));
}
