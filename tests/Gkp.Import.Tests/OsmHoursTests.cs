using System.Text.Json;
using System.Text.Json.Serialization;
using Gkp.Engine;

namespace Gkp.Import.Tests;

/// <summary>What counts is what the engine of the catalog answers for a day, not how the schedule looks.</summary>
public sealed class OsmHoursTests
{
    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private static readonly CatalogEngine Engine = new();

    [Theory]
    [InlineData("Mo-Fr 09:00-18:00", "09:00-18:00 09:00-18:00 09:00-18:00 09:00-18:00 09:00-18:00 - -")]
    [InlineData("Mo-Fr 09:00-18:00; Sa 09:00-12:00", "09:00-18:00 09:00-18:00 09:00-18:00 09:00-18:00 09:00-18:00 09:00-12:00 -")]
    [InlineData("Mo-Fr 09:00-18:00, Sa 09:00-12:00", "09:00-18:00 09:00-18:00 09:00-18:00 09:00-18:00 09:00-18:00 09:00-12:00 -")]
    [InlineData("Mo-Fr 08:00-12:00,13:00-17:00", "08:00-12:00,13:00-17:00 08:00-12:00,13:00-17:00 08:00-12:00,13:00-17:00 08:00-12:00,13:00-17:00 08:00-12:00,13:00-17:00 - -")]
    [InlineData("Tu 08:00-12:00, 13:00-17:00", "- 08:00-12:00,13:00-17:00 - - - - -")]
    [InlineData("Tu 08:00-12:00, Tu 13:00-17:00", "- 08:00-12:00,13:00-17:00 - - - - -")]
    [InlineData("Tu 13:00-17:00,08:00-12:00", "- 08:00-12:00,13:00-17:00 - - - - -")]
    [InlineData("10:00-18:00", "10:00-18:00 10:00-18:00 10:00-18:00 10:00-18:00 10:00-18:00 10:00-18:00 10:00-18:00")]
    [InlineData("Mo-Su 10:00-18:00; Th 10:00-21:00", "10:00-18:00 10:00-18:00 10:00-18:00 10:00-21:00 10:00-18:00 10:00-18:00 10:00-18:00")]
    [InlineData("Mo-Su 10:00-18:00, Th 10:00-21:00", "10:00-18:00 10:00-18:00 10:00-18:00 10:00-21:00 10:00-18:00 10:00-18:00 10:00-18:00")]
    [InlineData("Mo-Su 10:00-18:00; Tu off", "10:00-18:00 - 10:00-18:00 10:00-18:00 10:00-18:00 10:00-18:00 10:00-18:00")]
    [InlineData("Mo-Su 10:00-18:00; Tu closed", "10:00-18:00 - 10:00-18:00 10:00-18:00 10:00-18:00 10:00-18:00 10:00-18:00")]
    [InlineData("Sa-Mo 10:00-18:00", "10:00-18:00 - - - - 10:00-18:00 10:00-18:00")]
    [InlineData("Mo,We-Th,Su 10:00-18:00", "10:00-18:00 - 10:00-18:00 10:00-18:00 - - 10:00-18:00")]
    [InlineData("Mo, We 10:00-18:00", "10:00-18:00 - 10:00-18:00 - - - -")]
    [InlineData("Fr-Sa 20:00-02:00", "- - - - 20:00-02:00 20:00-02:00 -")]
    [InlineData("Fr-Sa 20:00-26:00", "- - - - 20:00-02:00 20:00-02:00 -")]
    [InlineData("Fr 20:00-24:00; Sa 20:00-00:00", "- - - - 20:00-24:00 20:00-24:00 -")]
    [InlineData("Mo-Sa 20:00-02:00; Su off", "20:00-02:00 20:00-02:00 20:00-02:00 20:00-02:00 20:00-02:00 20:00-02:00 -")]
    [InlineData("24/7", "00:00-24:00 00:00-24:00 00:00-24:00 00:00-24:00 00:00-24:00 00:00-24:00 00:00-24:00")]
    [InlineData("off", "- - - - - - -")]
    [InlineData("closed", "- - - - - - -")]
    [InlineData("mo-fr 9:00–17:00", "09:00-17:00 09:00-17:00 09:00-17:00 09:00-17:00 09:00-17:00 - -")]
    [InlineData("Mon - Tue: 09:00 - 17:00 ;", "09:00-17:00 09:00-17:00 - - - - -")]
    [InlineData("Mo 09:00-17:00 open", "09:00-17:00 - - - - - -")]
    [InlineData("Mo 10:00-14:00,12:00-18:00", "10:00-18:00 - - - - - -")]
    public void A_week_is_translated(string text, string week) =>
        Assert.Equal(week, string.Join(' ', Enumerable.Range(22, 7).Select(day => On(text, $"2027-03-{day}"))));

    [Theory]
    // Seasons, also past the turn of the year and to the last day of a month.
    [InlineData("Apr-Oct 10:00-18:00", "2027-03-31", "-")]
    [InlineData("Apr-Oct 10:00-18:00", "2027-04-01", "10:00-18:00")]
    [InlineData("Apr-Oct 10:00-18:00", "2027-10-31", "10:00-18:00")]
    [InlineData("Apr-Oct 10:00-18:00", "2027-11-01", "-")]
    [InlineData("Nov-Feb 10:00-16:00", "2028-02-29", "10:00-16:00")]
    [InlineData("Nov-Feb 10:00-16:00", "2027-01-01", "10:00-16:00")]
    [InlineData("Nov-Feb 10:00-16:00", "2028-03-01", "-")]
    [InlineData("Apr 15-Oct 15: Mo-Fr 10:00-18:00", "2027-04-14", "-")]
    [InlineData("Apr 15-Oct 15: Mo-Fr 10:00-18:00", "2027-04-15", "10:00-18:00")]
    [InlineData("Apr 15-Oct 15: Mo-Fr 10:00-18:00", "2027-04-17", "-")]
    [InlineData("Apr-Sep Mo-Su 09:00-18:00; Oct-Mar Tu-Su 09:00-16:00", "2027-10-04", "-")]
    [InlineData("Apr-Sep Mo-Su 09:00-18:00; Oct-Mar Tu-Su 09:00-16:00", "2027-10-05", "09:00-16:00")]
    [InlineData("Jan,Mar 10:00-18:00", "2027-02-10", "-")]
    [InlineData("Jan,Mar 10:00-18:00", "2027-03-10", "10:00-18:00")]
    // Single days of every year.
    [InlineData("Mo-Su 10:00-18:00; Dec 24 10:00-14:00", "2027-12-24", "10:00-14:00")]
    [InlineData("Mo-Su 10:00-18:00; Dec 24 10:00-14:00", "2027-12-25", "10:00-18:00")]
    [InlineData("Mo-Su 10:00-18:00; Jan 01,Dec 25-26 off", "2027-12-26", "-")]
    [InlineData("Mo-Su 10:00-18:00; Dec 24,31 off", "2027-12-31", "-")]
    [InlineData("Mo-Su 10:00-18:00; Dec 24-Jan 06 off", "2028-01-06", "-")]
    [InlineData("Mo-Su 10:00-18:00; Dec 24-Jan 06 off", "2028-01-07", "10:00-18:00")]
    // The order of OpenStreetMap: the later rule wins, with a season or without.
    [InlineData("Jul-Aug off; Mo off; Dec 24 off; Oct-Jun Tu-Su 10:00-18:00", "2027-12-24", "10:00-18:00")]
    [InlineData("Tu-Su 10:00-18:00; Jul-Aug 10:00-20:00; Mo off", "2027-07-05", "-")]
    [InlineData("Tu-Su 10:00-18:00; Jul-Aug 10:00-20:00; Mo off", "2027-07-06", "10:00-20:00")]
    // Certain years.
    [InlineData("Mo-Su 10:00-18:00; 2027 Jul 05-2027 Jul 09 off", "2027-07-09", "-")]
    [InlineData("Mo-Su 10:00-18:00; 2027 Jul 05-09 off", "2028-07-05", "10:00-18:00")]
    [InlineData("Mo-Su 10:00-18:00; 2027 Dec 24 10:00-12:00", "2027-12-24", "10:00-12:00")]
    [InlineData("Mo-Su 10:00-18:00, 2027 Dec 24 off", "2027-12-24", "-")]
    public void Seasons_and_dates_are_translated(string text, string date, string expected) => Assert.Equal(expected, On(text, date));

    [Theory]
    [InlineData("Mo-Fr 09:00-18:00; PH off", "-")]
    [InlineData("Mo-Fr 09:00-18:00, PH off", "-")]
    [InlineData("Mo-Fr 09:00-18:00; Sa,Su,PH off", "-")]
    [InlineData("Apr-Oct Mo-Fr 09:00-18:00; PH off", "-")]
    [InlineData("Mo-Su,PH 09:00-18:00", "09:00-18:00")]
    [InlineData("24/7", "00:00-24:00")]
    // Nothing is said about holidays.
    [InlineData("Mo-Fr 09:00-18:00", "unknown")]
    [InlineData("09:00-18:00", "unknown")]
    // A schedule cannot say that holidays have hours of their own, or are like Sundays.
    [InlineData("Mo-Fr 09:00-18:00; PH 10:00-16:00", "unknown")]
    [InlineData("Mo-Sa 09:00-18:00; Su,PH 10:00-16:00", "unknown")]
    [InlineData("Mo-Fr,PH 09:00-18:00", "unknown")]
    [InlineData("Mo-Su 09:00-18:00; Dec PH off", "unknown")]
    // Taken literally the later rule holds on a holiday, which hardly anybody means.
    [InlineData("PH off; Mo-Fr 09:00-18:00", "unknown")]
    public void A_holiday_is_only_known_when_it_is_said(string text, string expected) =>
        // A Monday in the season of all rules above.
        Assert.Equal(expected, On(text, "2027-11-01", isHoliday: true));

    [Theory]
    [InlineData("\"by appointment\"", "comment")]
    [InlineData("Mo-Fr 09:00-17:00 \"by appointment\"", "comment")]
    [InlineData("Mo-Fr 09:00-17:00; Sa \"by appointment", "comment")]
    [InlineData("Mo-Fr 09:00-17:00 || \"by appointment\"", "fallback")]
    [InlineData("Mo-Fr 09:00-17:00 || Sa 10:00-12:00", "fallback")]
    [InlineData("Mo-Su 17:00+", "open end")]
    [InlineData("Mo-Su 17:00-23:00+", "open end")]
    [InlineData("sunrise-sunset", "sunrise or sunset")]
    [InlineData("08:00-(dusk-00:30)", "sunrise or sunset")]
    [InlineData("Sa[1] 10:00-12:00", "certain weekdays of a month")]
    [InlineData("Mo-Fr 09:00-17:00; Sa[-1] off", "certain weekdays of a month")]
    [InlineData("week 1-53/2 Fr 08:00-12:00", "calendar weeks")]
    [InlineData("Mo-Fr 08:00-16:00; SH off", "school holidays")]
    [InlineData("Mo-Su 08:00-16:00; easter off", "easter")]
    [InlineData("Mo-Fr 08:00-16:00; PH unknown", "unknown")]
    [InlineData("2027 off; Mo-Su 08:00-16:00", "whole years")]
    [InlineData("Mo-Su 08:00-16:00; 2027 Dec 01-20 Th 08:00-20:00", "weekdays of a certain year")]
    [InlineData("Mo-Su 08:00-16:00, 2027 Dec 01 18:00-20:00", "additional hours on a date")]
    [InlineData("2027 Dec 24 off; Mo-Su 08:00-16:00", "a general rule after one for a date")]
    [InlineData("Mo-Fr 25:00-26:00", "impossible time")]
    [InlineData("Mo-Fr 09:60-17:00", "impossible time")]
    [InlineData("Mo-Fr 10:00-10:00", "impossible time")]
    [InlineData("Mo-Fr 10:00-49:00", "impossible time")]
    [InlineData("Sa 21:00-18:00", "implausible night")]
    [InlineData("Feb 30 10:00-12:00", "impossible date")]
    // Only the times or the days are missing or strange.
    [InlineData("Mo-Fr", "other form")]
    [InlineData("Apr-Oct", "other form")]
    [InlineData("open", "other form")]
    [InlineData("seasonal", "other form")]
    [InlineData("", "other form")]
    [InlineData(";", "other form")]
    [InlineData("Mo-Fr 09:00", "other form")]
    [InlineData("Mo-Fr 09-17", "other form")]
    [InlineData("Mo-Fr 09.00-17.00", "other form")]
    [InlineData("Mo-Fr 9am-5pm", "other form")]
    [InlineData("Mo-Fr 09:00-05:00pm", "other form")]
    [InlineData("Mo-Fr 09:00-17:00,", "other form")]
    [InlineData("Mo-Fr 24/7", "other form")]
    [InlineData("Di-Do 09:00-17:00", "other form")]
    [InlineData("Mo-Fr 09:00-12:00 13:00-17:00", "other form")]
    [InlineData("Mo-Fr 09:00-17:00 Sa 09:00-12:00", "other form")]
    [InlineData("Mo-Fr 09:00-17:00/00:30", "other form")]
    [InlineData("Mo-Fr 09:00-17:00; PH Su off", "other form")]
    [InlineData("Mo-Fr 09:00-17:00; PH -1 day off", "other form")]
    [InlineData("Mo-Su 08:00-16:00; Dec 24-20 off", "other form")]
    [InlineData("Mo-Su 08:00-16:00; 2027 Dec 24,Dec 26,2028 Jan 01 off, 2027 Dec 31-Jan 02 off", "other form")]
    // They say when it is closed, but not when it is open.
    [InlineData("Su off", "no regular hours")]
    [InlineData("PH off", "no regular hours")]
    [InlineData("2027 Oct 01-2027 Oct 20 10:00-18:00", "no regular hours")]
    // They can be read in two ways.
    [InlineData("Mo-Fr 09:00-12:00; Mo-Fr 13:00-17:00", "later hours replace others")]
    [InlineData("Mo-Fr 09:00-12:00; Tu 13:00-17:00", "later hours replace others")]
    [InlineData("Mo-Fr 09:00-18:00, Fr 09:00-16:00", "additional hours overlap others")]
    [InlineData("Mo-Fr 09:00-18:00, Dec 24 09:00-12:00", "additional hours overlap others")]
    [InlineData("Apr-Oct Mo-Fr 09:00-18:00; Sa 10:00-14:00", "a general rule after a season")]
    [InlineData("Su off; Mo-Su 10:00-18:00", "a rule without effect")]
    [InlineData("Mo-Fr 09:00-18:00; Mo-Fr 09:00-17:00", "a rule without effect")]
    public void What_is_not_understood_for_sure_is_refused(string text, string reason) =>
        Assert.Equal(reason, Assert.Throws<NotUnderstoodException>(() => OsmHours.Translate(text)).Message);

    [Fact]
    public void What_may_have_been_cut_off_is_refused()
    {
        var text = string.Join("; ", Enumerable.Repeat("Mo 09:00-10:00", 20))[..255];

        Assert.Equal("possibly cut off", Assert.Throws<NotUnderstoodException>(() => OsmHours.Translate(text)).Message);
    }

    [Fact]
    public void The_schedule_is_as_short_as_the_statement()
    {
        var schedule = OsmHours.Translate("Mo-Fr 09:00-18:00; Dec 24-Jan 06 off; PH off");

        Assert.Equal(
            """{"weekly":[{"days":["mo","tu","we","th","fr"],"intervals":[{"from":"09:00","until":"18:00"}]},{"days":["sa","su"],"intervals":[]},"""
            + """{"days":["mo","tu","we","th","fr","sa","su"],"intervals":[],"season":{"from":"12-24","until":"01-06"}}],"exceptions":[],"publicHolidays":"closed"}""",
            JsonSerializer.Serialize(schedule, Json));
    }

    /// <summary>The hours the engine answers for the day, "-" when it is closed.</summary>
    private static string On(string text, string date, bool isHoliday = false)
    {
        var schedule = JsonSerializer.SerializeToElement(OsmHours.Translate(text), Json);
        var day = Assert.Single(Engine.Hours(new HoursRequest(schedule, date, date, new(isHoliday ? [date] : [], []))).Days);
        return day.Status switch
        {
            "open" => string.Join(',', day.Intervals.Select(interval => $"{interval.From}-{interval.Until}")),
            "closed" => "-",
            _ => day.Status,
        };
    }
}
