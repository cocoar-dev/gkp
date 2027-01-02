using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gkp.Platform.Api;

// The HTTP contract of /api/v1. Property names are camelCase and enum values snake_case on the wire.

public readonly record struct Position(double Lat, double Lon);

public sealed record Address(string? Street, string? Postcode, string? Locality, string? Region, string? Country);

/// <summary>A text in the languages somebody wrote it in, at least one.</summary>
public sealed record LocalizedText(string? De, string? En);

/// <summary>What a place is besides its category, such as a speakeasy.</summary>
/// <param name="Key">One of the features of <c>/reference</c>.</param>
/// <param name="Note">The theme of a themed bar, or how to find the door of a hidden one.</param>
public sealed record Feature(string Key, LocalizedText? Note);

/// <summary>Whether a business operates. Not to be confused with <see cref="Resolution"/>, which is about the identifier.</summary>
public enum OperatingStatus
{
    Unknown,
    Operational,
    TemporarilyClosed,
    PermanentlyClosed,
}

public sealed record PlaceSummary
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public required string Category { get; init; }
    public IReadOnlyList<Feature> Features { get; init; } = [];
    public required Position Position { get; init; }

    /// <summary>
    /// True when the place may well be somewhere else, otherwise missing: its address contradicts the position, or no source with
    /// people on site knows it and nothing else speaks for it. Such a position does not belong on a map or into a route.
    /// </summary>
    public bool? PositionDoubtful { get; init; }
    public string? TimeZone { get; init; }
    public Address? Address { get; init; }

    /// <summary>What it is, in a few words.</summary>
    public LocalizedText? ShortDescription { get; init; }
    public Image? Image { get; init; }
    public required OperatingStatus OperatingStatus { get; init; }

    /// <summary>The keys of the sources that its facts are from, at least one. <c>/reference</c> says how to name them.</summary>
    public required IReadOnlyList<string> Sources { get; init; }

    /// <summary>A person entered at least one of the facts.</summary>
    public required bool Curated { get; init; }

    /// <summary>The attributes with a contradiction nobody decided yet.</summary>
    public required IReadOnlyList<string> Conflicts { get; init; }

    /// <summary>Distance to the point asked for.</summary>
    public double? Metres { get; init; }

    /// <summary>Only in the answer to a search with <c>at</c> or <c>opening</c>.</summary>
    public Opening? Opening { get; init; }
}

public enum Coverage
{
    /// <summary>The question named no area.</summary>
    Unknown,

    /// <summary>No source was imported here: an empty answer says nothing about the area.</summary>
    None,
    Partly,
    Covered,
}

/// <param name="Truncated">There are more places that match, or may be.</param>
public sealed record SearchAnswer(long Revision, Coverage Coverage, bool Truncated, IReadOnlyList<PlaceSummary> Items);

/// <summary>What became of an identifier, independent of whether the business still exists.</summary>
public enum Resolution
{
    Active,

    /// <summary>The place was merged into another one, which <see cref="PlaceAnswer.Place"/> holds.</summary>
    Redirected,

    /// <summary>The identifier was picked while two places were merged that are separate today. See the candidates.</summary>
    Ambiguous,
    Withdrawn,
    UnknownId,
}

/// <param name="Id">The identifier as it was asked for. A consumer keeps it, also after a redirect.</param>
public sealed record PlaceAnswer(Guid Id, Resolution Resolution, long Revision, PlaceProfile? Place, IReadOnlyList<PlaceSummary>? Candidates);

public sealed record ResolveQuestion(IReadOnlyList<PlaceReference> Items);

/// <param name="Revision">The catalog revision at which the consumer picked the place.</param>
public sealed record PlaceReference(Guid Id, long? Revision);

public sealed record ResolveAnswer(long Revision, IReadOnlyList<PlaceAnswer> Items);

public sealed record PlaceProfile
{
    public required Guid Id { get; init; }

    /// <summary>The last revision that changed the place. Expected by every change of it.</summary>
    public required long Revision { get; init; }
    public required string Name { get; init; }
    public IReadOnlyList<string> Aliases { get; init; } = [];
    public required string Category { get; init; }
    public IReadOnlyList<Feature> Features { get; init; } = [];
    public required Position Position { get; init; }

    /// <summary>As <see cref="PlaceSummary.PositionDoubtful"/>.</summary>
    public bool? PositionDoubtful { get; init; }
    public string? TimeZone { get; init; }
    public Address? Address { get; init; }
    public string? Website { get; init; }
    public string? Phone { get; init; }
    public string? Email { get; init; }
    public required OperatingStatus OperatingStatus { get; init; }

    /// <summary>The schedule as entered. Use <c>/places/{id}/hours</c> for the hours of a day.</summary>
    public JsonElement? OpeningHours { get; init; }
    public int? VisitMinutes { get; init; }

    /// <summary>What it is, in a few words.</summary>
    public LocalizedText? ShortDescription { get; init; }
    public string? Description { get; init; }
    public Image? Image { get; init; }
    public required bool Curated { get; init; }
    public required IReadOnlyList<string> Conflicts { get; init; }

    /// <summary>Every published attribute with its origin.</summary>
    public required IReadOnlyDictionary<string, Fact> Facts { get; init; }
}

/// <summary>A picture of Wikimedia Commons. Whoever shows it has to name its author and its license next to it.</summary>
/// <param name="Url">The picture itself, up to 960 pixels wide when it was imported.</param>
/// <param name="SmallUrl">The same picture 330 pixels wide, for a list. Missing when nobody knows a smaller version.</param>
/// <param name="Page">The page of the file, with the original and what else is known about it.</param>
/// <param name="Author">As the author wants to be named. Missing when the license does not ask for it.</param>
/// <param name="License">Its name, such as <c>CC BY-SA 4.0</c>.</param>
/// <param name="LicenseUrl">Missing when there is no text to it, such as for the public domain.</param>
/// <param name="Width">Of the picture at <paramref name="Url"/>, in pixels. Missing together with the height.</param>
public sealed record Image(string Url, string? SmallUrl, string Page, string? Author, string License, string? LicenseUrl, int? Width, int? Height);

public enum FactState
{
    Known,
    Conflicting,
}

public sealed record Fact(JsonElement Value, FactState State, FactSource Source, IReadOnlyList<FactAlternative> Alternatives);

public sealed record FactAlternative(JsonElement Value, FactSource Source);

/// <summary>Where a value is from. <see cref="Key"/> is <c>editorial</c> for what a person entered.</summary>
public sealed record FactSource
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public string? License { get; init; }
    public string? ExternalId { get; init; }
    public string? Release { get; init; }
    public string? Url { get; init; }
    public string? Note { get; init; }
    public DateOnly? ObservedOn { get; init; }
    public bool? Pinned { get; init; }
    public DateTimeOffset? ValidUntil { get; init; }

    /// <summary>Who entered it, only for editors.</summary>
    public string? RecordedBy { get; init; }
    public DateTimeOffset? RecordedAt { get; init; }
}

/// <param name="Known">Whether the catalog has opening hours for the place at all.</param>
/// <param name="State">Conflicting hours are no basis for a promise that a place is open.</param>
/// <param name="HolidaysKnown">Otherwise a public holiday looks like any other day.</param>
/// <param name="Opening">Only when asked for with <c>at</c>. Does not depend on the days.</param>
public sealed record HoursAnswer(
    Guid Id,
    long Revision,
    bool Known,
    FactState State,
    string? TimeZone,
    bool HolidaysKnown,
    FactSource? Source,
    IReadOnlyList<HoursDay> Days,
    Opening? Opening = null);

/// <summary>Whether a place is open at a moment. All times are local to it, such as <c>2026-12-26T18:00</c>.</summary>
/// <param name="At">The moment.</param>
/// <param name="Status"><c>open</c>, <c>closed</c> or <c>unknown</c>, which does not mean closed.</param>
/// <param name="ChangesAt">
/// When an open place closes or a closed one opens. Missing when nobody can say, for example because a day without known hours lies in between,
/// and when it does not change within the next 7 days.
/// </param>
public sealed record Opening(string At, string Status, string? ChangesAt);

/// <param name="Status"><c>open</c>, <c>closed</c> or <c>unknown</c>.</param>
/// <param name="Reason">
/// <c>exception</c>, <c>holiday</c>, <c>special_day</c> such as Christmas Eve, <c>weekly</c>, <c>not_covered</c>, <c>outside_validity</c>, <c>permanently_closed</c>
/// or <c>temporarily_closed</c>, which is <c>unknown</c>: nobody knows on which day the place opens again.
/// </param>
public sealed record HoursDay(DateOnly Date, string Status, string Reason, IReadOnlyList<HoursInterval> Intervals, string? Note);

/// <summary>Local times as <c>HH:mm</c>; <c>24:00</c> is midnight at the end of the day.</summary>
public sealed record HoursInterval(string From, string Until, string? LastAdmission, bool UntilNextDay, bool LastAdmissionNextDay);

// Editing

/// <param name="Value">See the attributes of <c>/reference</c> for the form of each value.</param>
/// <param name="Pinned">Imported values never raise a conflict against it.</param>
public sealed record EntryInput(string Attribute, JsonElement Value, bool Pinned = false, DateTimeOffset? ValidUntil = null, EntryOrigin? Origin = null);

public sealed record EntryOrigin(string? Url, string? Note, DateOnly? ObservedOn);

/// <summary>Needs at least <c>name</c>, <c>category</c> and <c>position</c>.</summary>
public sealed record CreatePlace(IReadOnlyList<EntryInput> Entries);

/// <summary>Applied together or not at all. An entry replaces the current one of its attribute.</summary>
/// <param name="Retract">Attributes whose entry no longer counts, so that the sources decide again.</param>
/// <param name="Report">An open report about the place that the change settles.</param>
public sealed record EditPlace(
    long ExpectedRevision, IReadOnlyList<EntryInput>? Entries, IReadOnlyList<string>? Retract, string? Note, long? Report);

/// <param name="ExpectedRevision">For <c>unmerge</c> the revision of the place it was merged into, which is the one a client gets.</param>
public sealed record ChangePlaceState(long ExpectedRevision, string? Note);

/// <param name="Into">Keeps its identifier. The other one redirects to it.</param>
public sealed record MergePlace(long ExpectedRevision, Guid Into, string? Note);

public sealed record SimilarQuestion(string Name, Position Position, string? Category, Address? Address, string? Website, string? Phone);

public sealed record SimilarPlace(PlaceSummary Place, Evidence Evidence);

/// <param name="Verdict"><c>same</c> or <c>uncertain</c>.</param>
/// <param name="Name">Agreement of the names from 0 to 1.</param>
public sealed record Evidence(string Verdict, double Metres, double Name, IReadOnlyList<string> Reasons);

// Inspection

public sealed record PlaceSources(IReadOnlyList<EntryInfo> Entries, IReadOnlyList<RecordInfo> Records, IReadOnlyList<PlaceSummary> Merged);

public sealed record EntryInfo(
    Guid Id,
    Guid PlaceId,
    string Attribute,
    JsonElement Value,
    FactSource Source,
    long RecordedRevision,
    string? RetractedBy,
    long? RetractedRevision);

/// <param name="LinkKind"><c>created</c>, <c>matched</c> or <c>manual</c>.</param>
/// <param name="Missing">The latest import of the region no longer contains the record. That closes nothing.</param>
public sealed record RecordInfo(
    long Id,
    Guid? PlaceId,
    string Source,
    string SourceName,
    string ExternalId,
    string Release,
    string Region,
    double? Confidence,
    IReadOnlyDictionary<string, JsonElement> Claims,
    string? LinkKind,
    string? LinkedBy,
    IReadOnlyList<Evidence>? Evidence,
    bool Missing);

public sealed record HistoryItem(long Revision, DateTimeOffset At, string Actor, string Action, string? Note, IReadOnlyList<HistoryChange> Changes);

public sealed record HistoryChange(string Attribute, JsonElement? Before, JsonElement? After);

// Imports

/// <summary>A delivery of an import tool that nobody has checked yet.</summary>
public sealed record IntakeInfo(long Id, string Source, string Release, string Region, string Tool, DateTimeOffset RetrievedAt, bool Complete, int? Records);

public enum BatchStatus
{
    Checked,

    /// <summary>A finding forbids publishing without <see cref="PublishBatch.Force"/>.</summary>
    Blocked,
    Publishing,
    Published,
    Rejected,
}

public sealed record BatchInfo(
    long Id,
    string Source,
    string Release,
    string Region,
    DateTimeOffset RetrievedAt,
    DateTimeOffset SealedAt,
    string SealedBy,
    int Records,
    BatchStatus Status,
    IReadOnlyList<Finding> Findings,
    BatchResult? Result,
    string? DecidedBy,
    long? PublishedRevision,
    string? Failure);

/// <param name="Code">Stable name, such as <c>many_missing</c>.</param>
/// <param name="Severity"><c>info</c>, <c>warning</c> or <c>blocking</c>.</param>
public sealed record Finding(string Code, string Severity, int Count, string? Detail);

/// <param name="Created">New places, also those that may turn out to be another one.</param>
/// <param name="Matched">New records linked to places that existed.</param>
/// <param name="Merged">Places that the catalog had twice and that are one now.</param>
/// <param name="Changed">Linked records with other claims than before.</param>
/// <param name="Open">Records of the batch about which a person is asked.</param>
/// <param name="Missing">Records the batch no longer contains.</param>
/// <param name="Unlinked">Records of a source that only adds to places of others, when none of these is meant.</param>
public sealed record BatchResult(
    int Created, int Matched, int Merged, int Changed, int Unchanged, int Open, int Missing, int PlacesChanged, double Seconds, int Unlinked = 0);

public sealed record PublishBatch(bool Force = false);

/// <param name="Tool">The import tool that fetches what is due. Null when none was ever there.</param>
public sealed record RegionsAnswer([property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] ToolInfo? Tool, IReadOnlyList<RegionInfo> Regions);

/// <param name="Present">It was there within the last minutes.</param>
public sealed record ToolInfo(string Version, DateTimeOffset SeenAt, bool Present);

/// <summary>A country, a state or a city whose places can be imported.</summary>
/// <param name="Name">In English. Missing when the import tool does not offer the region.</param>
/// <param name="Countries">ISO 3166-1. Empty when the region has no code of its own.</param>
/// <param name="Part">A part of its country, such as a state.</param>
/// <param name="Offered">The import tool can fetch it by itself.</param>
/// <param name="On">It is kept up to date.</param>
/// <param name="ChosenBy">Who decided so last.</param>
public sealed record RegionInfo(
    string Key,
    string? Name,
    IReadOnlyList<string> Countries,
    bool Part,
    bool Offered,
    bool On,
    string? ChosenBy,
    DateTimeOffset? ChosenAt,
    RegionState State,
    IReadOnlyList<RegionSource> Sources);

public enum RegionState
{
    /// <summary>Nothing of it was imported.</summary>
    Available,

    /// <summary>It was, and nobody fetches it again by itself.</summary>
    Imported,

    /// <summary>It is kept up to date, and nothing is due.</summary>
    Current,

    /// <summary>Something is due and waits for its turn.</summary>
    Waiting,
    Running,

    /// <summary>A delivery waits for a decision, or could not be fetched.</summary>
    Attention,
}

/// <param name="RetrievedAt">Of the data that are published, as <paramref name="Records"/> and <paramref name="Release"/>.</param>
/// <param name="DueAt">When it will be fetched again.</param>
/// <param name="Batch">The one that waits for a decision.</param>
/// <param name="Failure">Why the last attempt brought nothing.</param>
public sealed record RegionSource(
    string Source, SourceState State, int? Records, string? Release, DateTimeOffset? RetrievedAt, DateTimeOffset? DueAt, long? Batch, string? Failure);

public enum SourceState
{
    Missing,
    Current,

    /// <summary>It is due.</summary>
    Waiting,

    /// <summary>The import tool fetches it.</summary>
    Running,

    /// <summary>It is checked, matched and published.</summary>
    Publishing,

    /// <summary>A person has to decide about the delivery.</summary>
    Review,
    Failed,
}

/// <param name="On">Whether the region is kept up to date from now on. Its places stay in any case.</param>
public sealed record ChooseRegion(bool On);

/// <summary>A region in words: see <see cref="RegionInfo"/>.</summary>
public sealed record RegionName(string Key, string? Name, IReadOnlyList<string> Countries, bool Part);

/// <param name="Next">What to give as <c>before</c> for the older ones. Null when there are none.</param>
public sealed record RunsAnswer(IReadOnlyList<RunInfo> Items, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? Next);

/// <summary>An import the service asked for by itself.</summary>
/// <param name="FinishedAt">When the import tool was done with it.</param>
/// <param name="Batch">What was made from the delivery.</param>
/// <param name="Report">What the import tool left out, line by line.</param>
/// <param name="Failure">Why it brought nothing, or why it could not be published.</param>
public sealed record RunInfo(
    long Id,
    string Source,
    RegionName Region,
    RunState State,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    string? Release,
    int? Records,
    long? Batch,
    IReadOnlyList<Finding> Findings,
    BatchResult? Result,
    IReadOnlyList<string> Report,
    string? Failure);

public enum RunState
{
    /// <summary>The import tool has not begun yet.</summary>
    Waiting,
    Running,

    /// <summary>It is being checked or published.</summary>
    Publishing,
    Published,

    /// <summary>Somebody has to decide about the delivery.</summary>
    Review,

    /// <summary>Nobody decided about it, and a newer one is published.</summary>
    Outdated,
    Rejected,
    Failed,
}

/// <param name="Current">What has begun or is asked for.</param>
/// <param name="Upcoming">The first ones of what comes next.</param>
/// <param name="UpcomingCount">All of them.</param>
public sealed record ScheduleAnswer(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] ToolInfo? Tool,
    IReadOnlyList<RunInfo> Current,
    IReadOnlyList<UpcomingRun> Upcoming,
    int UpcomingCount,
    IReadOnlyList<ScheduleInfo> Sources);

/// <param name="At">The earliest moment. Only one import runs at a time.</param>
public sealed record UpcomingRun(string Source, RegionName Region, DateTimeOffset At);

/// <summary>When a source is fetched again.</summary>
/// <param name="Days">Between two imports of the same region.</param>
/// <param name="Paused">Nothing of it is fetched, not even for a new region.</param>
/// <param name="From">From when on an import may begin, such as <c>22:00</c>. The same as <paramref name="Until"/> for the whole day.</param>
/// <param name="Zone">The time zone of both, such as <c>Europe/Vienna</c>.</param>
/// <param name="ChangedBy">Missing as long as it is the one of the settings.</param>
/// <param name="NextAt">When the next region is due.</param>
public sealed record ScheduleInfo(
    string Source, int Days, bool Paused, string From, string Until, string Zone, string? ChangedBy, DateTimeOffset? ChangedAt, DateTimeOffset? NextAt);

public sealed record ChangeSchedule(int Days, bool Paused, string From, string Until, string Zone);

/// <param name="Region">Without it all regions that are kept up to date.</param>
public sealed record StartRun(string Source, string? Region);

public sealed record RejectBatch(string? Note);

/// <param name="Kind"><c>match</c>: is it a place the catalog has already? <c>continuity</c>: is it still the same place?</param>
/// <param name="Place">The place of the record until the decision. For <c>match</c> the import created it.</param>
public sealed record ReviewInfo(
    long Id,
    string Kind,
    RecordInfo Record,
    IReadOnlyDictionary<string, JsonElement>? Proposed,
    PlaceSummary Place,
    IReadOnlyList<SimilarPlace> Candidates);

public sealed record ReviewList(int Open, IReadOnlyList<ReviewInfo> Items);

public enum ReviewDecision
{
    /// <summary>
    /// The record describes <see cref="DecideReview.PlaceId"/>. For <c>match</c> its own place is merged into that one.
    /// </summary>
    Link,

    /// <summary>The record describes a new place. For <c>match</c> it keeps its own.</summary>
    Create,

    /// <summary>For <c>continuity</c>: it is still the same place, take the new claims.</summary>
    Keep,

    /// <summary>The record describes no place that belongs into the catalog. For <c>match</c> its own place is withdrawn.</summary>
    Dismiss,
}

public sealed record DecideReview(ReviewDecision Decision, Guid? PlaceId, string? Note);

// Reports

public enum ReportTopic
{
    /// <summary>Closed for good.</summary>
    Closed,
    OpeningHours,
    Position,

    /// <summary>Needs a text.</summary>
    Other,
}

public enum ReportStatus
{
    Open,
    Done,
    Declined,
}

public sealed record CreateReport(ReportTopic Topic, string? Text);

/// <param name="Status">Only an open report can be done or declined, and only a decided one opened again.</param>
/// <param name="Note">The answer to whoever reported it.</param>
public sealed record DecideReport(ReportStatus Status, string? Note);

/// <param name="Place">The one that counts today. When the place was merged, the one it redirects to.</param>
/// <param name="PlaceChanged">The place changed since the report. Maybe it is right already.</param>
/// <param name="Decisions">In the order they were made.</param>
public sealed record ReportInfo(
    long Id,
    PlaceSummary Place,
    ReportTopic Topic,
    string? Text,
    string ReportedBy,
    DateTimeOffset ReportedAt,
    bool PlaceChanged,
    ReportStatus Status,
    IReadOnlyList<ReportDecision> Decisions);

/// <param name="By">Who decided, only for editors.</param>
/// <param name="Revision">The change of the place that settled the report, only for editors.</param>
public sealed record ReportDecision(ReportStatus Status, string? Note, DateTimeOffset At, string? By, long? Revision);

/// <param name="Open">All open reports that the caller may see, whatever the question was.</param>
public sealed record ReportList(int Open, IReadOnlyList<ReportInfo> Items);

// Administration. What is null here says that there is none, so the answers do not leave it out.

/// <summary>How the service is.</summary>
/// <param name="Backup">Null when nobody ever noted one.</param>
/// <param name="Concerns">What somebody should look after. Empty when all is well.</param>
public sealed record StateAnswer(
    ServiceInfo Service,
    DatabaseInfo Database,
    CatalogInfo Catalog,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] BackupInfo? Backup,
    SignInInfo SignIn,
    IReadOnlyList<SourceAge> Sources,
    LoadInfo Load,
    IReadOnlyList<Concern> Concerns);

public sealed record ServiceInfo(string Version, DateTimeOffset StartedAt);

/// <param name="Migration">The newest one that was applied.</param>
public sealed record DatabaseInfo(string Version, long SizeBytes, string Migration);

/// <param name="ChangedAt">Null as long as the catalog is empty.</param>
/// <param name="Places">Active places.</param>
public sealed record CatalogInfo(
    long Revision, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? ChangedAt, int Places, int OpenReviews, int OpenReports);

/// <summary>The last run of the backup.</summary>
/// <param name="LastSuccessAt">Of the last run that succeeded. Null when none did.</param>
public sealed record BackupInfo(
    DateTimeOffset FinishedAt,
    bool Succeeded,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? SizeBytes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Note,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? LastSuccessAt);

/// <param name="Kind">As <see cref="MeAnswer.SignIn"/>.</param>
/// <param name="Answers">Whether the identity provider does. Null without one.</param>
public sealed record SignInInfo(string Kind, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] bool? Answers);

/// <param name="Overdue">The data of the region should be imported again.</param>
public sealed record SourceAge(string Source, string Name, string Region, string Release, DateTimeOffset RetrievedAt, int AgeDays, bool Overdue);

/// <param name="Parallel">How many requests run at the same time at most.</param>
/// <param name="Running">Those that run now, this one included.</param>
/// <param name="Refused">Since the start, because there were too many.</param>
public sealed record LoadInfo(int Parallel, int Running, long Refused);

public enum Concern
{
    /// <summary>Nobody ever noted a backup.</summary>
    BackupMissing,

    /// <summary>The last run failed.</summary>
    BackupFailed,

    /// <summary>The last one that succeeded is too old.</summary>
    BackupOverdue,
    SourceOverdue,
    SignInUnavailable,

    /// <summary>A delivery of the schedule waits for a decision.</summary>
    ImportWaiting,

    /// <summary>A region that is kept up to date could not be fetched.</summary>
    ImportFailed,

    /// <summary>Regions are kept up to date, and no import tool is there to fetch them.</summary>
    ImportToolMissing,
}

public enum CallerKind
{
    Person,

    /// <summary>Only ever used the API, with tokens that name nobody.</summary>
    Service,
}

/// <summary>Somebody who uses the service. The numbers are of the last 30 days and a minute old at most.</summary>
/// <param name="Id">The identifier of the sign-in.</param>
/// <param name="Name">Null when no token had one.</param>
/// <param name="Permissions">At the last use. What only an agent may do counts as long as nothing else is known.</param>
/// <param name="Uses">The last one first.</param>
/// <param name="Days">In their order, without those on which nothing was asked.</param>
public sealed record CallerInfo(
    string Id,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Name,
    CallerKind Kind,
    IReadOnlyList<string> Permissions,
    DateTimeOffset FirstAt,
    DateTimeOffset LastAt,
    IReadOnlyList<CallerUse> Uses,
    IReadOnlyList<CallerDay> Days);

/// <param name="Way"><c>web</c> for the user interface, <c>agent</c> for the tools of agents, otherwise <c>api</c>.</param>
/// <param name="Client">What the token was issued to. Null for the user interface, and when the token does not say it.</param>
public sealed record CallerUse(
    string Way, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Client, DateTimeOffset LastAt, long Requests);

/// <param name="Day">In UTC.</param>
public sealed record CallerDay(DateOnly Day, long Requests);

/// <summary>Who has access, as the identity provider says it. Who used it already is in <see cref="CallerInfo"/>.</summary>
/// <param name="Groups">Those that belong to this service.</param>
/// <param name="Members">Who is in one of these groups, also through another group.</param>
/// <param name="Connections">What people connected with this service, such as an assistant. The newest first.</param>
public sealed record DirectoryAnswer(IReadOnlyList<DirectoryGroup> Groups, IReadOnlyList<DirectoryMember> Members, IReadOnlyList<Connection> Connections);

/// <param name="HasPermissions">Whether its members may do anything because of it.</param>
public sealed record DirectoryGroup(string Name, bool HasPermissions);

/// <param name="Id">The same as in <see cref="CallerInfo"/>.</param>
public sealed record DirectoryMember(string Id, string Name, CallerKind Kind);

/// <param name="Caller">Who made it. The same as in <see cref="CallerInfo"/>.</param>
/// <param name="Client">Null when neither the provider nor a request named it.</param>
/// <param name="LastAt">Null when it was not used, or not in the last 90 days.</param>
public sealed record Connection(
    string Id,
    string Caller,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Client,
    DateTimeOffset CreatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? LastAt = null);

/// <param name="Next">For <c>before</c>, to go on. Null at the end.</param>
public sealed record ActivityAnswer(
    IReadOnlyList<ActivityItem> Items, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Next);

/// <summary>Something that was done.</summary>
/// <param name="Kind">
/// A change of the catalog, such as <c>edit</c> or <c>import</c>; <c>report</c>, <c>report_done</c>, <c>report_declined</c> and <c>report_open</c>
/// for what people report; <c>seal</c> and <c>reject</c> for batches; <c>region_…</c> and <c>schedule_…</c> for what is fetched.
/// </param>
/// <param name="Note">What was reported and the answers to it only for editors.</param>
/// <param name="Place">The one that counts today. Null for what is about many places.</param>
/// <param name="Revision">Of the change, or of the one that settled the report.</param>
/// <param name="Batch">The one that was sealed, rejected or imported.</param>
public sealed record ActivityItem(
    DateTimeOffset At,
    string Actor,
    string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Note,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] ActivityPlace? Place,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? Revision,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? Report,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? Batch);

public sealed record ActivityPlace(Guid Id, string Name);

// Overview

public sealed record QualityAnswer(
    long Revision,
    int Places,
    int Curated,
    int Withdrawn,
    int Merged,
    int WithConflicts,
    int OpenReviews,
    IReadOnlyList<CountItem> Categories,
    IReadOnlyList<CountItem> OperatingStatus,
    IReadOnlyList<CountItem> Attributes,
    IReadOnlyList<CoverageInfo> Coverage);

public sealed record CountItem(string Key, int Count);

/// <summary>
/// A region that was imported from a source. The reference has only those that say where the catalog knows places, the
/// quality also those of sources that add to them.
/// </summary>
/// <param name="Bounds">West, south, east and north.</param>
public sealed record CoverageInfo(string Source, string Region, string Release, int Records, DateTimeOffset RetrievedAt, IReadOnlyList<double> Bounds);

public sealed record ReferenceAnswer(
    IReadOnlyList<CategoryGroupInfo> Groups,
    IReadOnlyList<CategoryInfo> Categories,
    IReadOnlyList<FeatureInfo> Features,
    IReadOnlyList<SourceInfo> Sources,
    IReadOnlyList<string> Attributes,
    IReadOnlyList<CoverageInfo> Coverage);

/// <summary>What there is, for the first page. Counts the places that a search finds.</summary>
public sealed record OverviewAnswer(long Revision, int Places, IReadOnlyList<CategoryOverview> Categories);

/// <param name="Image">Of the best known place that has one large enough for a page. Missing when none has.</param>
public sealed record CategoryOverview(string Key, int Count, Image? Image);

public sealed record CategoryGroupInfo(string Key, string En, string De, string Emoji, string Color);

public sealed record CategoryInfo(string Key, string Group, double Weight, string En, string De, string Emoji);

public sealed record FeatureInfo(string Key, string En, string De);

/// <param name="License">Missing for <c>editorial</c>: what a person entered here needs no license.</param>
public sealed record SourceInfo(string Key, string Name, string? License, string? LicenseUrl, string? Attribution);

/// <param name="Id">Tells apart people of the same name.</param>
/// <param name="Permissions">Some of <c>read</c>, <c>suggest</c>, <c>edit</c>, <c>publish</c> and <c>admin</c>.</param>
/// <param name="SignIn"><c>development</c> without an identity provider, otherwise <c>oidc</c>.</param>
/// <param name="Passkeys">Whether this person can set up a passkey here, for <c>/auth/passkeys</c>.</param>
/// <param name="AgentAddress">Where agents reach their endpoint. Missing when it is not configured.</param>
/// <param name="PeopleAddress">Where people and their permissions are managed. Only for <c>admin</c>, and missing when it is not configured.</param>
/// <param name="HasDirectory">Whether <c>/admin/directory</c> says who has access. Only for <c>admin</c>.</param>
public sealed record MeAnswer(
    string Id, string Name, IReadOnlyList<string> Permissions, string SignIn, bool Passkeys, MapSettings Map, string? AgentAddress,
    string? PeopleAddress, bool HasDirectory);

/// <summary>The section <c>Map</c> of the configuration: where the browser gets the street map from.</summary>
/// <param name="TilesUrl">A TileJSON with vector tiles in the schema of OpenMapTiles. It names its attribution, and its tiles are on the same host.</param>
/// <param name="GlyphsUrl">The letters of its names, with <c>{fontstack}</c> and <c>{range}</c>. Needs Noto Sans in regular and italic.</param>
public sealed record MapSettings(
    string TilesUrl = "https://tiles.openfreemap.org/planet",
    string GlyphsUrl = "https://tiles.openfreemap.org/fonts/{fontstack}/{range}.pbf");
