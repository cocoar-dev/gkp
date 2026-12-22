using System.Globalization;
using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;
using FactState = Gkp.Platform.Api.FactState;
using HoursAnswer = Gkp.Platform.Api.HoursAnswer;

namespace Gkp.Platform.Catalog;

public sealed class OpeningHours(CatalogReader catalog, PlaceReader places, CatalogEngine engine, TimeProvider clock)
{
    private const int DefaultDays = 7;

    // Evaluated for a place without opening hours: every day is unknown.
    private static readonly JsonElement NoSchedule = JsonElement.Parse("{}");

    public async Task<HoursAnswer> Read(Guid id, DateOnly? from, DateOnly? until, CancellationToken cancellationToken)
    {
        var answer = await catalog.Read(async s => (await places.Resolve(s, [new(id, null)], editor: false))[0], cancellationToken);
        var place = answer.Place ?? throw ProblemException.NotFound($"There is no place {id}.");
        var fact = place.Facts.GetValueOrDefault(Attributes.OpeningHours);
        var first = from ?? PlaceTime.Today(place.TimeZone!, clock.GetUtcNow());
        var last = until ?? (first <= DateOnly.MaxValue.AddDays(-DefaultDays) ? first.AddDays(DefaultDays - 1) : first);
        var hours = engine.Hours(new(fact?.Value ?? NoSchedule, Iso(first), Iso(last), Calendar(place.TimeZone!, first, last),
            place.Facts.GetValueOrDefault(Attributes.OperatingStatus)?.Value.GetString()));
        return new(place.Id, answer.Revision, fact is not null, fact?.State ?? FactState.Known, place.TimeZone, hours.HolidaysKnown, fact?.Source,
            [.. hours.Days.Select(d => new Api.HoursDay(DateOnly.ParseExact(d.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture), d.Status, d.Reason,
                [.. d.Intervals.Select(i => new Api.HoursInterval(i.From, i.Until, i.LastAdmission, i.UntilNextDay, i.LastAdmissionNextDay))], d.Note))]);
    }

    private static HoursCalendar? Calendar(string zone, DateOnly from, DateOnly until) => HolidayCalendar.Holidays(zone, from, until) is { } holidays
        ? new([.. holidays.Select(Iso)], [.. HolidayCalendar.SpecialDays(from, until).Select(Iso)])
        : null;

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
