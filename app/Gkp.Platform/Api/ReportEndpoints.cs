using System.ComponentModel;
using System.Security.Claims;
using Gkp.Platform.Hosting;
using Gkp.Platform.Identity;
using Gkp.Platform.Reports;

namespace Gkp.Platform.Api;

/// <summary>The endpoints for what people report about places.</summary>
internal static class ReportEndpoints
{
    public static void MapReports(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");
        var suggest = api.MapGroup("").RequireAuthorization(Permissions.Suggest);

        suggest.MapGroup("").LimitQuestions().MapGet("/reports", (
            [Description("Only reports in one of these states: open, done and declined, separated by commas.")] string? status,
            [Description("Only reports about this place and those that were merged into it.")] Guid? place,
            int? limit, ClaimsPrincipal user, Permissions permissions, ReportReader reports, CancellationToken cancellationToken) =>
            reports.Find(status, place, limit, OnlyOf(user, permissions), cancellationToken));

        suggest.MapGroup("").LimitChanges().MapPost("/places/{id:guid}/reports", async (
            Guid id, CreateReport request, ClaimsPrincipal user, Permissions permissions, ReportInbox inbox, ReportReader reports,
            CancellationToken cancellationToken) =>
        {
            var report = await inbox.Add(user.Identifier(), user.Actor(), id, request, cancellationToken);
            return TypedResults.Json(
                await reports.One(report, OnlyOf(user, permissions), cancellationToken), statusCode: StatusCodes.Status201Created);
        }).Produces<ReportInfo>(StatusCodes.Status201Created);

        api.MapGroup("").RequireAuthorization(Permissions.Edit).LimitChanges().MapPost("/reports/{id:long}/decide", async (
            long id, DecideReport request, ClaimsPrincipal user, ReportInbox inbox, ReportReader reports, CancellationToken cancellationToken) =>
        {
            await inbox.Decide(user.Actor(), id, request, cancellationToken);
            return await reports.One(id, reporter: null, cancellationToken);
        });
    }

    /// <summary>The reporter whose reports somebody sees, or null for an editor, who sees all.</summary>
    private static string? OnlyOf(ClaimsPrincipal user, Permissions permissions) =>
        permissions.Has(user, Permissions.Edit) ? null : user.Identifier();
}
