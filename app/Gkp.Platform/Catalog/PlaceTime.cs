using GeoTimeZone;
using Gkp.Platform.Api;

namespace Gkp.Platform.Catalog;

internal static class PlaceTime
{
    public static string Zone(Position position) => TimeZoneLookup.GetTimeZone(position.Lat, position.Lon).Result;

    /// <summary>The date and time at the place. Without data for its zone in the system it is UTC.</summary>
    public static DateTime Local(string zone, DateTimeOffset now) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var found) ? TimeZoneInfo.ConvertTime(now, found).DateTime : now.UtcDateTime;
}
