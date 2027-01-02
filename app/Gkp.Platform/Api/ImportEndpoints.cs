using System.Security.Claims;
using Gkp.Platform.Identity;
using Gkp.Platform.Importing;
using Gkp.Platform.Reviews;

namespace Gkp.Platform.Api;

/// <summary>The endpoints for imports and for the questions they leave open.</summary>
internal static class ImportEndpoints
{
    public static void MapImports(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");
        MapBatches(api.MapGroup("").RequireAuthorization(Permissions.Publish));
        MapRegions(api.MapGroup("/regions").RequireAuthorization(Permissions.Publish));
        MapRuns(api.MapGroup("").RequireAuthorization(Permissions.Publish));
        MapReviews(api.MapGroup("/reviews").RequireAuthorization(Permissions.Edit));
    }

    private static void MapBatches(RouteGroupBuilder publish)
    {
        publish.MapGet("/intake", (BatchReader batches, CancellationToken cancellationToken) => batches.Intake(cancellationToken));

        publish.MapPost("/intake/{id:long}/seal", async (
            long id, ClaimsPrincipal user, BatchSealer sealer, BatchReader batches, CancellationToken cancellationToken) =>
        {
            var batch = await sealer.Seal(id, user.Actor(), cancellationToken);
            return TypedResults.Created($"/api/v1/batches/{batch}", await batches.One(batch, cancellationToken));
        });

        publish.MapGet("/batches", (BatchReader batches, CancellationToken cancellationToken) => batches.All(cancellationToken));
        publish.MapGet("/batches/{id:long}", (long id, BatchReader batches, CancellationToken cancellationToken) => batches.One(id, cancellationToken));

        publish.MapPost("/batches/{id:long}/publish", async (
            long id, PublishBatch request, ClaimsPrincipal user, BatchPublisher publisher, BatchReader batches, CancellationToken cancellationToken) =>
        {
            await publisher.Request(id, user.Actor(), request.Force, cancellationToken);
            return TypedResults.Accepted($"/api/v1/batches/{id}", await batches.One(id, cancellationToken));
        });

        publish.MapPost("/batches/{id:long}/reject", async (
            long id, RejectBatch request, ClaimsPrincipal user, BatchPublisher publisher, BatchReader batches, CancellationToken cancellationToken) =>
        {
            await publisher.Reject(id, user.Actor(), request.Note, cancellationToken);
            return await batches.One(id, cancellationToken);
        });
    }

    private static void MapRegions(RouteGroupBuilder regions)
    {
        regions.MapGet("", (RegionChoices choices, CancellationToken cancellationToken) => choices.All(cancellationToken));

        regions.MapGet("/map", async (RegionChoices choices, CancellationToken cancellationToken) =>
            TypedResults.Text(await choices.Map(cancellationToken), "application/geo+json"))
            .WithDescription("The borders of the regions as GeoJSON. The property 'key' of each says which one it is.");

        regions.MapPut("/{region}", (
            string region, ChooseRegion request, ClaimsPrincipal user, RegionChoices choices, CancellationToken cancellationToken) =>
            choices.Choose(region, request.On, user.Actor(), cancellationToken));

        regions.MapPost("/{region}/refresh", (string region, ClaimsPrincipal user, RegionChoices choices, CancellationToken cancellationToken) =>
            choices.Refresh(region, user.Actor(), cancellationToken));
    }

    private static void MapRuns(RouteGroupBuilder publish)
    {
        publish.MapGet("/runs", (
            int? limit, long? before, string? source, string? region, string? state, ImportRuns runs, CancellationToken cancellationToken) =>
            runs.All(limit, before, source, region, state, cancellationToken));

        publish.MapPost("/runs", async (StartRun request, ClaimsPrincipal user, ImportRuns runs, CancellationToken cancellationToken) =>
            TypedResults.Accepted("/api/v1/schedule", await runs.Start(request, user.Actor(), cancellationToken)));

        publish.MapGet("/schedule", (ImportRuns runs, CancellationToken cancellationToken) => runs.Schedule(cancellationToken));

        publish.MapPut("/schedule/{source}", (
            string source, ChangeSchedule request, ClaimsPrincipal user, ImportRuns runs, CancellationToken cancellationToken) =>
            runs.Change(source, request, user.Actor(), cancellationToken));
    }

    private static void MapReviews(RouteGroupBuilder reviews)
    {
        reviews.MapGet("", (string? kind, int? limit, ReviewReader reader, CancellationToken cancellationToken) =>
            reader.Open(kind, limit, cancellationToken));

        reviews.MapPost("/{id:long}/decide", async (
            long id, DecideReview request, ClaimsPrincipal user, ReviewDecisions decisions, CancellationToken cancellationToken) =>
        {
            await decisions.Decide(user.Actor(), id, request, cancellationToken);
            return TypedResults.NoContent();
        });
    }
}
