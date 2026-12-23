using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Gkp.Platform.Search;

namespace Gkp.Platform.Agents;

/// <summary>What a model has to know so that it does not conclude more from an answer than the catalog knows.</summary>
internal static class AgentNotes
{
    public const string NoRegions = "No region was imported yet. The catalog has only what people entered, so an empty search proves nothing.";

    private const string Doubtful = "may be somewhere else than its position says. Do not use the position for a map or a route.";

    public static IEnumerable<string> On(SearchQuestion question, SearchAnswer answer)
    {
        if (answer.Truncated)
        {
            yield return answer.Items.Count < question.Limit
                ? "There may be more places that match than are given here. Narrow the search with a category or a smaller area."
                : "More places match than are given here. Narrow the search with a category or an area, or raise the limit.";
        }

        if (question.OnlyKnownHours)
        {
            yield return "Places whose opening hours are not known are not in this answer, and there are many of them. Add 'unknown' to 'opening' to get them as well.";
        }

        if (answer.Coverage == Coverage.None)
        {
            yield return "No source was imported for this area. That a place is missing here does not mean that it does not exist. get_coverage lists the known regions.";
        }
        else if (answer.Coverage == Coverage.Partly)
        {
            yield return "The catalog knows only a part of this area. That a place is missing here does not mean that it does not exist. get_coverage lists the known regions.";
        }
        else if (answer.Items.Count == 0 && question.Opening is not null)
        {
            yield return "No place was found that is known to be in this state at that moment. Search without 'opening' to see what else there is.";
        }
        else if (answer.Items.Count == 0)
        {
            yield return answer.Coverage == Coverage.Covered
                ? "The catalog knows this area but no such place in it. It can still exist without any source knowing it. Try fewer or other words, or no category."
                : "Nothing was found, which does not mean that the place does not exist: the catalog knows only the regions of get_coverage. Try fewer or other words.";
        }

        if (answer.Items.Any(p => p.PositionDoubtful == true))
        {
            yield return $"A place with positionDoubtful {Doubtful}";
        }

        var judged = answer.Items.Where(p => p.Opening is { Status: not PlaceSearch.UnknownState }).ToList();
        if (judged.Where(p => p.Conflicts.Contains(Attributes.OpeningHours)).Select(p => p.Name).ToList() is { Count: > 0 } conflicting)
        {
            yield return $"The sources contradict each other about the hours of: {string.Join(", ", conflicting)}. Do not promise that such a place is open.";
        }

        if (judged.Any(p => !HolidayCalendar.Knows(p.TimeZone!)))
        {
            yield return UnknownHolidays;
        }
    }

    public static IEnumerable<string> On(PlaceAnswer answer, PlaceProfile place)
    {
        if (answer.Resolution == Resolution.Redirected)
        {
            yield return $"The place {answer.Id} turned out to be the same as this one. Use the id {place.Id} from now on.";
        }

        if (answer.Resolution == Resolution.Withdrawn)
        {
            yield return "This place was taken out of the catalog and no search finds it. Do not recommend it.";
        }

        if (place.PositionDoubtful == true)
        {
            yield return $"The place {Doubtful}";
        }

        if (place.OperatingStatus == OperatingStatus.Unknown)
        {
            yield return "Nobody knows whether the place still operates. It is not known to be closed.";
        }

        if (place.OpeningHours is null && place.OperatingStatus != OperatingStatus.PermanentlyClosed)
        {
            yield return UnknownHours;
        }
    }

    public static IEnumerable<string> On(HoursAnswer answer)
    {
        if (answer.Days.Any(d => d.Reason == "temporarily_closed"))
        {
            yield return "The place is closed for a time, and nobody knows when it opens again.";
        }
        else if (!answer.Known && answer.Days.Any(d => d.Status == PlaceSearch.UnknownState))
        {
            yield return UnknownHours;
        }
        else if (answer.Days.Select(d => d.Status).Append(answer.Opening?.Status).Contains(PlaceSearch.UnknownState))
        {
            yield return "Where the status is 'unknown' nobody knows the hours. That does not mean that the place is closed.";
        }

        if (answer.State == FactState.Conflicting)
        {
            yield return "The sources contradict each other about these hours. Do not promise that the place is open.";
        }

        if (!answer.HolidaysKnown)
        {
            yield return UnknownHolidays;
        }
    }

    private const string UnknownHolidays = "The public holidays there are not known. On such a day the hours can be different.";

    private const string UnknownHours = "The opening hours are not known. That does not mean that the place is closed.";
}
