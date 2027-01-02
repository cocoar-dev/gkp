using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Gkp.Platform.Hosting;
using Npgsql;

namespace Gkp.Platform.Importing;

/// <summary>The regions of the world, which of them the catalog keeps up to date, and the decisions about it.</summary>
internal sealed class RegionChoices(
    CatalogReader catalog, NpgsqlDataSource database, ImportSchedule schedule, ImportSettings settings, TimeProvider clock)
{
    /// <summary>About a kilometre, which nobody sees on a map of a country.</summary>
    private const double MapTolerance = 0.01;

    public async Task<RegionsAnswer> All(CancellationToken cancellationToken)
    {
        var plan = await Plan(cancellationToken);
        return new(plan.Tool, [.. plan.Regions]);
    }

    /// <summary>The borders as GeoJSON, each with the key of its region. Also of what was imported once and is on no list.</summary>
    public Task<string> Map(CancellationToken cancellationToken) => catalog.Read(snapshot => snapshot.Connection.Scalar<string>("""
        with region as (
          select key, area from intake.region
          union all
          select distinct on (region) region, area from catalog.coverage
          where not exists (select from intake.region r where r.key = coverage.region) order by 1)
        select json_build_object('type', 'FeatureCollection', 'features', coalesce(json_agg(json_build_object(
          'type', 'Feature', 'properties', json_build_object('key', key),
          'geometry', st_asgeojson(st_simplifypreservetopology(area, $1), 3)::json) order by key), '[]'))::text
        from region
        """, snapshot.CancellationToken, MapTolerance), cancellationToken);

    public async Task<RegionInfo> Choose(string region, bool on, string actor, CancellationToken cancellationToken)
    {
        var known = await One(region, cancellationToken);
        if (on && !known.Offered)
        {
            throw ProblemException.Conflict("No import tool can fetch this region by itself.");
        }

        if (known.On != on)
        {
            await Note(region, on ? "on" : "off", actor, cancellationToken);
        }

        return await One(region, cancellationToken);
    }

    /// <summary>Fetches all sources of the region anew, as soon as it is its turn.</summary>
    public async Task<RegionInfo> Refresh(string region, string actor, CancellationToken cancellationToken)
    {
        if (!(await One(region, cancellationToken)).On)
        {
            throw ProblemException.Conflict("The region is not kept up to date.");
        }

        await Note(region, "now", actor, cancellationToken);
        return await One(region, cancellationToken);
    }

    private async Task Note(string region, string action, string actor, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await connection.Execute(
            "insert into intake.choice (region, action, actor, at) values ($1, $2, $3, $4)", cancellationToken, region, action, actor, clock.GetUtcNow());
        if (action == "off")
        {
            // What has begun comes to its end.
            await connection.Execute("delete from intake.job where region = $1 and started_at is null", cancellationToken, region);
        }

        await transaction.CommitAsync(CancellationToken.None);
        schedule.Hurry();
    }

    private async Task<RegionInfo> One(string region, CancellationToken cancellationToken) =>
        (await Plan(cancellationToken)).Regions.SingleOrDefault(r => r.Key == region)
            ?? throw ProblemException.NotFound($"There is no region '{region}'.");

    private Task<ImportPlan> Plan(CancellationToken cancellationToken) =>
        catalog.Read(snapshot => ImportPlan.Read(snapshot.Connection, settings, clock.GetUtcNow(), snapshot.CancellationToken), cancellationToken);
}
