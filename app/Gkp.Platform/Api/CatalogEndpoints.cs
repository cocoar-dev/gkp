using System.ComponentModel;
using System.Security.Claims;
using Gkp.Platform.Catalog;
using Gkp.Platform.Editing;
using Gkp.Platform.Hosting;
using Gkp.Platform.Identity;
using Gkp.Platform.Quality;
using Gkp.Platform.Search;

namespace Gkp.Platform.Api;

/// <summary>The endpoints of <c>/api/v1</c>. Each one names the permission it needs.</summary>
internal static class CatalogEndpoints
{
    private const int MaxReferences = 200;
    private const string AtForm = "'now', or a date and time without a zone, such as 2026-12-26T18:00, which is local to each place.";

    public static void MapCatalog(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");
        MapReading(api);
        MapInspecting(api);
        MapEditing(api);
    }

    private static void MapReading(RouteGroupBuilder api)
    {
        api.MapGet("/me", (ClaimsPrincipal user, Permissions permissions, AuthSettings auth, MapSettings map) =>
            new MeAnswer(
                user.Identifier(), user.Actor(), permissions.Of(user), auth.HasProvider ? "oidc" : "development",
                auth.OwnPage && user.Identity?.AuthenticationType == IdentitySetup.Provider, map, auth.Agents.Address,
                permissions.Has(user, Permissions.Admin) ? auth.PeopleAddress : null, permissions.Has(user, Permissions.Admin) && auth.HasDirectory))
            .RequireAuthorization();

        var read = api.MapGroup("").RequireAuthorization(Permissions.Read).LimitQuestions();

        read.MapGet("/reference", (Reference reference, CatalogReader catalog, CancellationToken cancellationToken) =>
            catalog.Read(async s => new ReferenceAnswer(
                reference.Groups, reference.Categories, reference.Features, await s.Sources(), Attributes.All, await s.Regions(supplements: false)), cancellationToken));

        read.MapGet("/overview", (CatalogOverview overview, CancellationToken cancellationToken) => overview.Read(cancellationToken));

        read.MapGet("/places", (PlaceSearch search, string? q, string? category, string? feature, double? lat, double? lon, double? radius, string? bbox,
            int? limit, bool? includeClosed,
            [Description($"Says of every hit whether it is open then. {AtForm}")] string? at,
            [Description("Only places in one of these states at that moment, or now without 'at': open, closed and unknown, separated by commas.")] string? opening,
            CancellationToken cancellationToken) =>
            search.Search(PlaceSearch.Question(q, category, feature, lat, lon, radius, bbox, limit, includeClosed, at, opening), cancellationToken));

        read.MapGet("/places/{id:guid}", async (
            Guid id, long? revision, ClaimsPrincipal user, Permissions permissions, CatalogReader catalog, PlaceReader places, CancellationToken cancellationToken) =>
        {
            var editor = permissions.Has(user, Permissions.Edit);
            var answer = (await catalog.Read(s => places.Resolve(s, [new(id, revision)], editor), cancellationToken))[0];
            return answer.Resolution == Resolution.UnknownId ? TypedResults.NotFound(answer) : Results.Ok(answer);
        }).Produces<PlaceAnswer>().Produces<PlaceAnswer>(StatusCodes.Status404NotFound);

        read.MapPost("/places/resolve", (
            ResolveQuestion question, ClaimsPrincipal user, Permissions permissions, CatalogReader catalog, PlaceReader places, CancellationToken cancellationToken) =>
        {
            if (question.Items.Count > MaxReferences)
            {
                throw ProblemException.Invalid($"One request resolves at most {MaxReferences} places.");
            }

            var editor = permissions.Has(user, Permissions.Edit);
            return catalog.Read(async s => new ResolveAnswer(s.Revision, await places.Resolve(s, question.Items, editor)), cancellationToken);
        });

        read.MapGet("/places/{id:guid}/hours", (
            Guid id, DateOnly? from, DateOnly? until, [Description($"Also says whether the place is open then. {AtForm}")] string? at,
            OpeningHours hours, CancellationToken cancellationToken) => hours.Read(id, from, until, Moment.Parse(at), cancellationToken));
    }

    private static void MapInspecting(RouteGroupBuilder api)
    {
        var edit = api.MapGroup("").RequireAuthorization(Permissions.Edit).LimitQuestions();
        edit.MapGet("/places/{id:guid}/sources", (Guid id, PlaceInspection inspection, CancellationToken cancellationToken) =>
            inspection.Sources(id, cancellationToken));
        edit.MapGet("/places/{id:guid}/history", (Guid id, PlaceInspection inspection, CancellationToken cancellationToken) =>
            inspection.History(id, cancellationToken));
        edit.MapPost("/places/similar", (SimilarQuestion question, SimilarPlaces similar, CancellationToken cancellationToken) =>
            similar.Find(question, cancellationToken));
        edit.MapGet("/quality", (QualityReport quality, CancellationToken cancellationToken) => quality.Read(cancellationToken));
    }

    private static void MapEditing(RouteGroupBuilder api)
    {
        var edit = api.MapGroup("/places").RequireAuthorization(Permissions.Edit).LimitChanges();

        edit.MapPost("", async (
            CreatePlace request, ClaimsPrincipal user, PlaceEditor editor, CatalogReader catalog, PlaceReader places, CancellationToken cancellationToken) =>
        {
            var id = await editor.Create(user.Actor(), request, cancellationToken);
            return TypedResults.Created($"/api/v1/places/{id}", await Answer(id, catalog, places, cancellationToken));
        });

        Change<EditPlace>("PUT", "/{id:guid}/entries", (editor, actor, id, request, ct) => editor.Edit(actor, id, request, ct));
        Change<ChangePlaceState>("POST", "/{id:guid}/withdraw", (editor, actor, id, request, ct) => editor.Withdraw(actor, id, request, ct));
        Change<ChangePlaceState>("POST", "/{id:guid}/reinstate", (editor, actor, id, request, ct) => editor.Reinstate(actor, id, request, ct));
        Change<ChangePlaceState>("POST", "/{id:guid}/unmerge", (editor, actor, id, request, ct) => editor.Unmerge(actor, id, request, ct));
        Change<MergePlace>("POST", "/{id:guid}/merge", (editor, actor, id, request, ct) => editor.Merge(actor, id, request, ct));

        void Change<T>(string method, string path, Func<PlaceEditor, string, Guid, T, CancellationToken, Task> change) =>
            edit.MapMethods(path, [method], async (
                Guid id, T request, ClaimsPrincipal user, PlaceEditor editor, CatalogReader catalog, PlaceReader places, CancellationToken cancellationToken) =>
            {
                await change(editor, user.Actor(), id, request, cancellationToken);
                return await Answer(id, catalog, places, cancellationToken);
            });
    }

    /// <summary>The place after a change, for the editor who made it.</summary>
    private static async Task<PlaceAnswer> Answer(Guid id, CatalogReader catalog, PlaceReader places, CancellationToken cancellationToken) =>
        (await catalog.Read(s => places.Resolve(s, [new(id, null)], editor: true), cancellationToken))[0];
}
