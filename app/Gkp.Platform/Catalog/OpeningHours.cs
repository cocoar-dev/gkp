using System.Globalization;
using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;
using FactState = Gkp.Platform.Api.FactState;
using HoursAnswer = Gkp.Platform.Api.HoursAnswer;
using Opening = Gkp.Platform.Api.Opening;

namespace Gkp.Platform.Catalog;

public sealed class OpeningHours(CatalogReader catalog, PlaceReader places, CatalogEngine engine, TimeProvider clock)
{
    private const int DefaultDays = 7;

    // Evaluated for a place without opening hours: every day is unknown.
    private static readonly JsonElement NoSchedule = JsonElement.Parse("{}");

    /// <param name="at">When given, the answer also says whether the place is open then. The days do not depend on it.</param>
    public async Task<HoursAnswer> Read(Guid id, DateOnly? from, DateOnly? until, Moment? at, CancellationToken cancellationToken)
    {
        var answer = await catalog.Read(async s => (await places.Resolve(s, [new(id, null)], editor: false))[0], cancellationToken);
        var place = answer.Place ?? throw ProblemException.NotFound($"There is no place {id}.");
        var fact = place.Facts.GetValueOrDefault(Attributes.OpeningHours);
        var operatingStatus = place.Facts.GetValueOrDefault(Attributes.OperatingStatus)?.Value.GetString();
        var first = from ?? DateOnly.FromDateTime(PlaceTime.Local(place.TimeZone!, clock.GetUtcNow()));
        var last = until ?? (first <= DateOnly.MaxValue.AddDays(-DefaultDays) ? first.AddDays(DefaultDays - 1) : first);
        var hours = engine.Hours(new(fact?.Value ?? NoSchedule, Iso(first), Iso(last), Calendar(place.TimeZone!, first, last), operatingStatus));
        return new(place.Id, answer.Revision, fact is not null, fact?.State ?? FactState.Known, place.TimeZone, hours.HolidaysKnown, fact?.Source,
            [.. hours.Days.Select(d => new Api.HoursDay(DateOnly.ParseExact(d.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture), d.Status, d.Reason,
                [.. d.Intervals.Select(i => new Api.HoursInterval(i.From, i.Until, i.LastAdmission, i.UntilNextDay, i.LastAdmissionNextDay))], d.Note))],
            at is null ? null : Judge([new(place.TimeZone!, fact?.Value, operatingStatus)], at)[0]);
    }

    /// <summary>Whether each of the places is open at a moment.</summary>
    public async Task<IReadOnlyDictionary<Guid, Opening>> At(CatalogSnapshot snapshot, IReadOnlyDictionary<Guid, Position> places, Moment at)
    {
        var rows = await snapshot.Connection.Query(
            "select id, facts #> '{opening_hours,value}', nullif(operating_status, 'unknown') from catalog.place where id = any($1)",
            row => (Id: row.GetGuid(0), Place: new Timetable(
                PlaceTime.Zone(places[row.GetGuid(0)]), row.IsDBNull(1) ? null : row.GetFieldValue<JsonElement>(1), row.Optional<string>(2))),
            snapshot.CancellationToken, places.Keys.ToArray());
        return rows.Zip(Judge([.. rows.Select(r => r.Place)], at)).ToDictionary(r => r.First.Id, r => r.Second);
    }

    private Opening[] Judge(IReadOnlyList<Timetable> places, Moment at)
    {
        var now = clock.GetUtcNow();
        // Most places of a question share their zone, and with it the time and the holidays.
        var zones = places.Select(p => p.Zone).Distinct().ToDictionary(zone => zone, zone =>
        {
            var local = at.Local ?? PlaceTime.Local(zone, now);
            var day = DateOnly.FromDateTime(local);
            return (At: Moment.Text(local), Calendar: Calendar(zone, Shift(day, -OpeningRequest.DaysBefore), Shift(day, OpeningRequest.DaysAfter)));
        });
        var states = engine.Openings([.. places.Select(p => new OpeningRequest(p.Schedule ?? NoSchedule, zones[p.Zone].At, zones[p.Zone].Calendar, p.OperatingStatus))]);
        return [.. places.Zip(states, (place, state) => new Opening(zones[place.Zone].At, state.Status, state.ChangesAt))];
    }

    /// <summary>A day some days later, or the last one there is.</summary>
    private static DateOnly Shift(DateOnly day, int days) =>
        DateOnly.FromDayNumber(Math.Clamp(day.DayNumber + days, DateOnly.MinValue.DayNumber, DateOnly.MaxValue.DayNumber));

    private static HoursCalendar? Calendar(string zone, DateOnly from, DateOnly until) => HolidayCalendar.Holidays(zone, from, until) is { } holidays
        ? new([.. holidays.Select(Iso)], [.. HolidayCalendar.SpecialDays(zone, from, until).Select(Iso)])
        : null;

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>What decides whether a place is open.</summary>
    private sealed record Timetable(string Zone, JsonElement? Schedule, string? OperatingStatus);
}
