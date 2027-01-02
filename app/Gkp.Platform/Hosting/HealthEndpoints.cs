using Gkp.Engine;
using Gkp.Platform.Catalog;
using Gkp.Platform.Identity;

namespace Gkp.Platform.Hosting;

internal static class HealthEndpoints
{
    public static void MapHealth(this WebApplication app)
    {
        app.MapGet("/health/live", () => new { status = "live" }).AllowAnonymous().ExcludeFromDescription();

        app.MapGet("/health/ready", async (DatabaseProbe database, DatabaseState state, CatalogEngine engine, CancellationToken cancellationToken) =>
        {
            var checks = new { database = await database.Answers(cancellationToken), migrations = state.IsReady, engine = engine.Keys("Ready").Count == 1 };
            var ready = checks.database && checks.migrations && checks.engine;
            return Results.Json(
                new { status = ready ? "ready" : "not_ready", checks },
                statusCode: ready ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
        }).AllowAnonymous().ExcludeFromDescription();

        // Old data is a warning. A restart would not help, so the status stays 200.
        app.MapGet("/health/data", async (CatalogReader catalog, TimeProvider clock, HealthSettings settings, ImportSettings imports, CancellationToken cancellationToken) =>
        {
            var ages = await catalog.Read(s => s.Ages(clock, settings.MaxAgeDays, imports), cancellationToken);
            return new
            {
                status = ages.Any(a => a.Overdue) ? "overdue" : "current",
                sets = ages.Select(a => new { a.Source, a.Region, a.Release, a.RetrievedAt, a.AgeDays, a.Overdue }),
            };
        }).RequireAuthorization(Permissions.Read).ExcludeFromDescription();
    }
}
