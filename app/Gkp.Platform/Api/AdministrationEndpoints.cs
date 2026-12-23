using System.ComponentModel;
using System.Security.Claims;
using Gkp.Platform.Administration;
using Gkp.Platform.Hosting;
using Gkp.Platform.Identity;

namespace Gkp.Platform.Api;

/// <summary>The endpoints for whoever looks after the service. They only read.</summary>
internal static class AdministrationEndpoints
{
    public static void MapAdministration(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/v1/admin").RequireAuthorization(Permissions.Admin).LimitQuestions();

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
