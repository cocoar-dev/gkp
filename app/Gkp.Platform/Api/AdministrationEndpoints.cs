using System.ComponentModel;
using System.Security.Claims;
using Gkp.Platform.Administration;
using Gkp.Platform.Hosting;
using Gkp.Platform.Identity;

namespace Gkp.Platform.Api;

/// <summary>The endpoints for whoever looks after the service. They change nothing in the catalog.</summary>
internal static class AdministrationEndpoints
{
    public static void MapAdministration(this IEndpointRouteBuilder app)
    {
        var all = app.MapGroup("/api/v1/admin").RequireAuthorization(Permissions.Admin);

        // They wait for the provider and not for the catalog, so they take none of its turns.
        all.MapGet("/directory", async (AccessDirectory directory, CallerReader callers, CancellationToken cancellationToken) =>
            await callers.Complete(await directory.Read(cancellationToken), cancellationToken));
        all.MapDelete("/connections/{id:guid}", async (Guid id, ClaimsPrincipal user, AccessDirectory directory, CancellationToken cancellationToken) =>
        {
            await directory.Disconnect(id, user, cancellationToken);
            return Results.NoContent();
        }).Produces(StatusCodes.Status204NoContent);

        var admin = all.MapGroup("").LimitQuestions();

        admin.MapGet("/state", (StateReader state, HealthSettings health, CancellationToken cancellationToken) => state.Read(health, cancellationToken));

        admin.MapGet("/callers", (CallerReader callers, CancellationToken cancellationToken) => callers.Read(cancellationToken));

        admin.MapGet("/activity", (
            int? limit,
            [Description("The 'next' of the answer before, to go on after it.")] string? before,
            [Description("Only what somebody with exactly this name did.")] string? actor,
            [Description("Only these kinds, such as edit, import or report_done, separated by commas.")] string? kind,
            ClaimsPrincipal user, Permissions permissions, ActivityReader activity, CancellationToken cancellationToken) =>
            activity.Read(limit, before, actor, kind, permissions.Has(user, Permissions.Edit), cancellationToken));
    }
}
