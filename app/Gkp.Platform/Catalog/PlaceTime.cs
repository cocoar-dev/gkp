using GeoTimeZone;
using Gkp.Platform.Api;

namespace Gkp.Platform.Catalog;

internal static class PlaceTime
{
    public static string Zone(Position position) => TimeZoneLookup.GetTimeZone(position.Lat, position.Lon).Result;

    /// <summary>The date at the place. Without data for its zone in the system it is the date in UTC.</summary>
    public static DateOnly Today(string zone, DateTimeOffset now) =>
        DateOnly.FromDateTime(TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var found) ? TimeZoneInfo.ConvertTime(now, found).DateTime : now.UtcDateTime);
}
