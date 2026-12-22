using Gkp.Engine;
using Gkp.Platform.Catalog;
using Gkp.Platform.Identity;
using Npgsql;

namespace Gkp.Platform.Hosting;

internal static class HealthEndpoints
{
    /// <summary>Beyond this age the data of a region should be imported again.</summary>
    private const int DefaultMaxAgeDays = 60;

    public static void MapHealth(this WebApplication app)
    {
        app.MapGet("/health/live", () => new { status = "live" }).AllowAnonymous().ExcludeFromDescription();

        app.MapGet("/health/ready", async (NpgsqlDataSource database, DatabaseState state, CatalogEngine engine, CancellationToken cancellationToken) =>
        {
            var checks = new { database = await Answers(database, cancellationToken), migrations = state.IsReady, engine = engine.Keys("Ready").Count == 1 };
            var ready = checks.database && checks.migrations && checks.engine;
            return Results.Json(
                new { status = ready ? "ready" : "not_ready", checks },
                statusCode: ready ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
        }).AllowAnonymous().ExcludeFromDescription();

        // Old data is a warning. A restart would not help, so the status stays 200.
        app.MapGet("/health/data", async (CatalogReader catalog, TimeProvider clock, IConfiguration configuration, CancellationToken cancellationToken) =>
        {
            var maxAge = configuration.GetValue("Health:MaxAgeDays", DefaultMaxAgeDays);
            var sets = await catalog.Read(s => s.Connection.Query(
                "select source_key, region, release, retrieved_at from catalog.coverage order by source_key, region",
                row =>
                {
                    var retrieved = row.GetFieldValue<DateTimeOffset>(3);
                    var age = (int)(clock.GetUtcNow() - retrieved).TotalDays;
                    return new { source = row.GetString(0), region = row.GetString(1), release = row.GetString(2), retrievedAt = retrieved, ageDays = age, overdue = age > maxAge };
                }, cancellationToken), cancellationToken);
            return new { status = sets.Any(s => s.overdue) ? "overdue" : "current", sets };
        }).RequireAuthorization(Permissions.Read).ExcludeFromDescription();
    }

    private static async Task<bool> Answers(NpgsqlDataSource database, CancellationToken cancellationToken)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            await using var command = database.CreateCommand("select 1");
            await command.ExecuteScalarAsync(patience.Token);
            return true;
        }
        catch (Exception exception) when (exception is NpgsqlException or OperationCanceledException)
        {
            return false;
        }
    }
}
