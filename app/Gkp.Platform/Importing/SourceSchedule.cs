using Gkp.Platform.Catalog;
using Gkp.Platform.Hosting;
using Npgsql;

namespace Gkp.Platform.Importing;

/// <summary>When a source is fetched again.</summary>
/// <param name="Days">Between two deliveries of the same region.</param>
/// <param name="Paused">Nothing of it is fetched, not even for a new region.</param>
/// <param name="From">From when on an import may begin, by the clock of the zone. The same as <paramref name="Until"/> for the whole day.</param>
/// <param name="Until">From when on no other one begins. One that runs goes on.</param>
/// <param name="ChangedBy">Null as long as it is the one of the settings.</param>
internal sealed record SourceSchedule(
    int Days, bool Paused, TimeOnly From, TimeOnly Until, TimeZoneInfo Zone, string? ChangedBy = null, DateTimeOffset? ChangedAt = null)
{
    public TimeSpan? Interval => Paused ? null : TimeSpan.FromDays(Days);

    /// <summary>The first moment from this one on at which an import may begin.</summary>
    public DateTimeOffset NextOpening(DateTimeOffset moment)
    {
        var local = TimeZoneInfo.ConvertTime(moment, Zone).DateTime;
        if (From == Until || TimeOnly.FromDateTime(local).IsBetween(From, Until))
        {
            return moment;
        }

        var opening = local.Date + From.ToTimeSpan();
        opening = opening > local ? opening : opening.AddDays(1);
        // In the night in which the clocks go forward, an hour does not exist.
        opening = Zone.IsInvalidTime(opening) ? opening.AddHours(1) : opening;
        return new DateTimeOffset(opening, Zone.GetUtcOffset(opening)).ToUniversalTime();
    }

    /// <summary>Of every source that can be fetched: what somebody set last, or the settings of the service.</summary>
    public static async Task<IReadOnlyDictionary<string, SourceSchedule>> Read(NpgsqlConnection connection, ImportSettings settings, CancellationToken cancellationToken)
    {
        var schedules = new OrderedDictionary<string, SourceSchedule>(ImportSettings.Sources.Select(source => KeyValuePair.Create(source, settings.Schedule(source))));
        foreach (var (source, schedule) in await connection.Query("""
            select distinct on (source_key) source_key, days, paused, opens, closes, zone, actor, at from intake.schedule order by source_key, id desc
            """, row => (row.GetString(0), new SourceSchedule(
                row.GetInt32(1), row.GetBoolean(2), row.GetFieldValue<TimeOnly>(3), row.GetFieldValue<TimeOnly>(4),
                TimeZoneInfo.FindSystemTimeZoneById(row.GetString(5)), row.GetString(6), row.GetFieldValue<DateTimeOffset>(7))), cancellationToken))
        {
            schedules[source] = schedule;
        }

        return schedules;
    }
}
