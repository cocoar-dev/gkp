using System.ComponentModel;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Gkp.Platform.Search;
using ModelContextProtocol.Server;

namespace Gkp.Platform.Agents;

/// <summary>The tools for agents. They ask the same as the HTTP API and only word the answer for a model.</summary>
internal sealed class AgentTools(CatalogReader catalog, PlaceSearch search, PlaceReader places, OpeningHours hours, Reference reference, TimeProvider clock)
{
    private const int DefaultHits = 10;

    [McpServerTool(Name = "search_places", Title = "Search places", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("""
        Finds places by name, kind, address or area. Give a text, an area, or both. A text can combine them, such as 'pubs in Exampletown'
        or 'Example Books High Street', and tolerates typing errors. An address with the number of the house, such as '9 High Street, Exampletown',
        finds the places there. For what is around a point, give lat, lon and radius without a text,
        and a category to narrow it.
        It also tells what is open: 'which pubs near here are open at 18:00' is one search with at and opening='open'. Do not ask
        get_opening_hours place by place for that.
        """)]
    public Task<FoundPlaces> Search(
        [Description("What to look for, in English or German: a name, a kind of place, a street or town, an address, or a combination. Example: 'modern art museum'")]
        string? q = null,
        [Description("Only these categories or groups of list_categories, separated by commas. Example: 'museum,gallery'")]
        string? category = null,
        [Description("Only places with one of these features of list_categories, separated by commas. Example: 'speakeasy'")]
        string? feature = null,
        [Description("Latitude of a point in degrees, together with lon. Hits get their distance to it. Example: 48.2")]
        double? lat = null,
        [Description("Longitude of the point in degrees. Example: 16.37")]
        double? lon = null,
        [Description("Only places within this distance of the point, in metres, at most 100000. Example: 800")]
        double? radius = null,
        [Description("How many hits to give, 1 to 200. 10 if missing.")]
        int? limit = null,
        [Description("Also give places that are closed for good, for example to find out whether one still exists. false if missing.")]
        bool? includeClosed = null,
        [Description("Tells of every hit whether it is open at this moment and until when. 'now', or a date and time local to the places, without a zone. Example: '2026-12-26T18:00'")]
        string? at = null,
        [Description("""
            Only places in one of these states at that moment, or now if at is missing: 'open', 'closed' and 'unknown', separated by commas.
            'open' leaves out the many places whose hours nobody knows, 'open,unknown' keeps them. Example: 'open'
            """)]
        string? opening = null,
        CancellationToken cancellationToken = default)
    {
        var question = PlaceSearch.Question(q, category, feature, lat, lon, radius, null, limit ?? DefaultHits, includeClosed, at, opening);
        return search.Search(question, async (snapshot, answer) =>
            new FoundPlaces(
                [.. answer.Items.Select(p => new FoundPlace(
                    p.Id, p.Name, p.Category, p.Address, p.Position, p.PositionDoubtful, p.Metres, p.ShortDescription,
                    p.OperatingStatus is OperatingStatus.TemporarilyClosed or OperatingStatus.PermanentlyClosed ? p.OperatingStatus : null, p.Opening))],
                answer.Truncated, answer.Coverage, [.. AgentNotes.On(question, answer)],
                Credits(await snapshot.Sources(), answer.Items.SelectMany(p => p.Sources))),
            cancellationToken);
    }

    [McpServerTool(Name = "get_place", Title = "Get a place", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Tells what the catalog knows about one place: address, contact, description, picture, whether it still operates, and what is not known.")]
    public Task<PlaceDetails> Place(
        [Description("The id of the place, from search_places. Example: '0197c2a4-5d1e-7c3a-9b60-2f4e8d1a7c55'")] string id,
        CancellationToken cancellationToken = default)
    {
        var asked = AgentArguments.Id(id);
        return catalog.Read(async snapshot =>
        {
            var answer = (await places.Resolve(snapshot, [new(asked, null)], editor: false))[0];
            var place = answer.Place ?? throw ProblemException.NotFound($"There is no place {asked}. search_places finds the id of a place by its name.");
            return new PlaceDetails
            {
                Id = place.Id,
                Name = place.Name,
                Aliases = Some(place.Aliases),
                Category = place.Category,
                Features = Some(place.Features),
                Address = place.Address,
                Position = place.Position,
                PositionDoubtful = place.PositionDoubtful,
                TimeZone = place.TimeZone,
                OperatingStatus = place.OperatingStatus,
                OpeningHoursKnown = place.OpeningHours is not null,
                VisitMinutes = place.VisitMinutes,
                ShortDescription = place.ShortDescription,
                Description = place.Description,
                Website = place.Website,
                Phone = place.Phone,
                Email = place.Email,
                Image = place.Image is { } image ? new(image.Url, image.Page, image.Author, image.License, image.LicenseUrl) : null,
                Unknown = [.. Attributes.All.Except(place.Facts.Keys)],
                Contradictory = place.Conflicts,
                Notes = [.. AgentNotes.On(answer, place)],
                Sources = Credits(await snapshot.Sources(), place.Facts.Values.Select(f => f.Source.Key)),
            };
        }, cancellationToken);
    }

    [McpServerTool(Name = "get_opening_hours", Title = "Get opening hours", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("""
        Tells for each day from one date to another when one place is open, with public holidays taken into account. Without dates it is the next 7 days.
        With at it also tells whether the place is open at that moment and until when. To find out which of several places are open, use
        search_places with at and opening instead.
        """)]
    public async Task<PlaceHours> Hours(
        [Description("The id of the place, from search_places. Example: '0197c2a4-5d1e-7c3a-9b60-2f4e8d1a7c55'")] string id,
        [Description("The first day. Today at the place if missing. Example: '2026-07-14'")] string? from = null,
        [Description("The last day. Six days after the first one if missing. Example: '2026-07-16'")] string? until = null,
        [Description("Also tells whether the place is open at this moment. 'now', or a date and time local to the place, without a zone. The days do not depend on it. Example: '2026-07-14T18:00'")]
        string? at = null,
        CancellationToken cancellationToken = default)
    {
        var answer = await hours.Read(AgentArguments.Id(id), AgentArguments.Day("from", from), AgentArguments.Day("until", until), Moment.Parse(at), cancellationToken);
        return new(
            answer.Id, answer.Known, answer.TimeZone, answer.Opening,
            [.. answer.Days.Select(d => new PlaceDay(d.Date, d.Date.DayOfWeek, d.Status, d.Reason, d.Intervals, d.Note))],
            [.. AgentNotes.On(answer)], answer.Source is { } source ? new(source.Name, source.License, null, null) : null);
    }

    [McpServerTool(Name = "list_categories", Title = "List categories", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists what search_places accepts as category (groups and the categories in them) and as feature, with their names.")]
    public KnownCategories Categories()
    {
        var categories = reference.Categories.ToLookup(c => c.Group);
        return new(
            [.. reference.Groups.Select(g => new KnownGroup(g.Key, new(g.De, g.En), [.. categories[g.Key].Select(c => new KnownKind(c.Key, new(c.De, c.En)))]))],
            [.. reference.Features.Select(f => new KnownKind(f.Key, new(f.De, f.En)))]);
    }

    [McpServerTool(Name = "get_coverage", Title = "Get the coverage", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the regions the catalog knows, from which source and how old the data are, and all sources with their licenses. Elsewhere an empty search proves nothing.")]
    public Task<KnownRegions> Coverage(CancellationToken cancellationToken = default) => catalog.Read(async snapshot =>
    {
        var sources = await snapshot.Sources();
        var regions = await snapshot.Regions(supplements: false);
        return new KnownRegions(
            [.. regions.Select(r => new KnownRegion(
                r.Region, sources.First(s => s.Key == r.Source).Name, r.Release, DateOnly.FromDateTime(r.RetrievedAt.UtcDateTime), clock.DaysSince(r.RetrievedAt),
                r.Records, new(r.Bounds[0], r.Bounds[1], r.Bounds[2], r.Bounds[3])))],
            regions.Count == 0 ? [AgentNotes.NoRegions] : [],
            [.. sources.Select(Named)]);
    }, cancellationToken);

    private static IReadOnlyList<Credit> Credits(IReadOnlyList<SourceInfo> known, IEnumerable<string> used)
    {
        var keys = used.ToHashSet();
        return [.. known.Where(s => keys.Contains(s.Key)).Select(Named)];
    }

    private static Credit Named(SourceInfo source) => new(source.Name, source.License, source.LicenseUrl, source.Attribution);

    /// <summary>An empty list would say that there are none, but nobody knows.</summary>
    private static IReadOnlyList<T>? Some<T>(IReadOnlyList<T> known) => known.Count > 0 ? known : null;
}
