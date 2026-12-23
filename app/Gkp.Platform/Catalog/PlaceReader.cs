using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;
using Npgsql;
using FactState = Gkp.Platform.Api.FactState;

namespace Gkp.Platform.Catalog;

/// <summary>Published places as the API shows them.</summary>
public sealed class PlaceReader
{
    /// <summary>What a person entered. An import can not deliver under this key, because the catalog has no such source.</summary>
    internal static SourceInfo Editorial { get; } = new(EditorialKey, "Editorial", null, null, null);

    private const string EditorialKey = "editorial";

    /// <summary>The columns of <see cref="Summary"/> for a place <c>p</c>.</summary>
    internal const string SummaryColumns = $$"""
        p.id, p.name, p.category, st_y(p.position::geometry), st_x(p.position::geometry), p.facts #> '{address,value}',
        p.operating_status, p.curated, p.conflicts, p.facts #> '{short_description,value}', p.facts #> '{features,value}',
        p.position_doubt is not null, p.facts #> '{image,value}',
        (select array_agg(distinct coalesce(r.source_key, '{{EditorialKey}}'))
         from (select distinct (f.value #>> '{origin,record}')::bigint as record from jsonb_each(p.facts) f) o left join catalog.record r on r.id = o.record)
        """;

    /// <summary>The number of columns that <see cref="Summary"/> takes.</summary>
    internal const int Columns = 14;

    internal static PlaceSummary Summary(NpgsqlDataReader row)
    {
        var position = new Position(row.GetDouble(3), row.GetDouble(4));
        return new()
        {
            Id = row.GetGuid(0),
            Name = row.GetString(1),
            Category = row.GetString(2),
            Position = position,
            TimeZone = PlaceTime.Zone(position),
            Address = row.IsDBNull(5) ? null : row.GetFieldValue<JsonElement>(5).Deserialize<Address>(CatalogEngine.Json),
            OperatingStatus = Status(row.GetString(6)),
            Curated = row.GetBoolean(7),
            Conflicts = row.GetFieldValue<string[]>(8),
            ShortDescription = row.IsDBNull(9) ? null : row.GetFieldValue<JsonElement>(9).Deserialize<LocalizedText>(CatalogEngine.Json),
            Features = row.IsDBNull(10) ? [] : row.GetFieldValue<JsonElement>(10).Deserialize<Feature[]>(CatalogEngine.Json)!,
            PositionDoubtful = row.GetBoolean(11) ? true : null,
            Image = row.IsDBNull(12) ? null : row.GetFieldValue<JsonElement>(12).Deserialize<Image>(CatalogEngine.Json),
            Sources = [.. row.GetFieldValue<string[]>(13).Order(StringComparer.Ordinal)],
        };
    }

    public async Task<IReadOnlyDictionary<Guid, PlaceSummary>> Summaries(CatalogSnapshot snapshot, IEnumerable<Guid> places)
    {
        var rows = await snapshot.Connection.Query(
            $"select {SummaryColumns} from catalog.place p where p.id = any($1)", Summary, snapshot.CancellationToken, places.ToArray());
        return rows.ToDictionary(p => p.Id);
    }

    /// <summary>What became of each identifier.</summary>
    /// <param name="editor">Also says who entered a value.</param>
    public async Task<IReadOnlyList<PlaceAnswer>> Resolve(CatalogSnapshot snapshot, IReadOnlyList<PlaceReference> references, bool editor)
    {
        var asked = references.Select(r => r.Id).ToArray();
        var targets = (await snapshot.Connection.Query(
            "select id, coalesce(merged_into, id) from catalog.place where id = any($1)",
            row => (Id: row.GetGuid(0), Target: row.GetGuid(1)), snapshot.CancellationToken, asked)).ToDictionary(p => p.Id, p => p.Target);

        // Whoever picked a place while another one was merged into it may have meant the other one.
        var meant = (await snapshot.Connection.Query("""
            select asked.nr::int - 1, coalesce(p.merged_into, p.id)
            from unnest($1::uuid[], $2::bigint[]) with ordinality asked (id, revision, nr)
            join catalog.place_merge m on m.target = asked.id
              and m.from_revision <= asked.revision and asked.revision < m.until_revision
            join catalog.place p on p.id = m.merged
            """, row => (Index: row.GetInt32(0), Place: row.GetGuid(1)), snapshot.CancellationToken,
            asked, references.Select(r => r.Revision).ToArray())).ToLookup(m => m.Index, m => m.Place);

        var candidates = references
            .Select((r, i) => targets.TryGetValue(r.Id, out var target) ? meant[i].Prepend(target).Distinct().ToArray() : [])
            .ToArray();
        var profiles = await Profiles(snapshot, candidates.Where(c => c.Length == 1).Select(c => c[0]), editor);
        var summaries = await Summaries(snapshot, candidates.Where(c => c.Length > 1).SelectMany(c => c));

        return [.. references.Select((reference, i) =>
        {
            PlaceAnswer Answer(Resolution resolution, PlaceProfile? place = null, IReadOnlyList<PlaceSummary>? among = null) =>
                new(reference.Id, resolution, snapshot.Revision, place, among);
            switch (candidates[i])
            {
                case []:
                    return Answer(Resolution.UnknownId);
                case [var only]:
                    var (profile, withdrawn) = profiles[only];
                    return Answer(withdrawn ? Resolution.Withdrawn : only == reference.Id ? Resolution.Active : Resolution.Redirected, profile);
                case var several:
                    return Answer(Resolution.Ambiguous, among: [.. several.Select(id => summaries[id])]);
            }
        })];
    }

    /// <summary>The entries by their identifier, with the revision that recorded each of them.</summary>
    internal static async Task<Dictionary<string, FactSource>> EntrySources(CatalogSnapshot snapshot, Guid[] entries, bool editor)
    {
        var rows = await snapshot.Connection.Query("""
            select e.id, e.origin_url, e.origin_note, e.observed_on, e.pinned, e.valid_until, e.recorded_by, v.created_at
            from catalog.entry e join catalog.revision v on v.id = e.recorded_revision
            where e.id = any($1)
            """, row => (Id: row.GetGuid(0).ToString(), Source: EntrySource(row, editor)), snapshot.CancellationToken, entries);
        return rows.ToDictionary(e => e.Id, e => e.Source);
    }

    private static FactSource EntrySource(NpgsqlDataReader row, bool editor) => new()
    {
        Key = Editorial.Key,
        Name = Editorial.Name,
        Url = row.Optional<string>(1),
        Note = row.Optional<string>(2),
        ObservedOn = row.IsDBNull(3) ? null : row.GetFieldValue<DateOnly>(3),
        Pinned = row.GetBoolean(4),
        ValidUntil = row.IsDBNull(5) ? null : row.GetFieldValue<DateTimeOffset>(5),
        RecordedBy = editor ? row.GetString(6) : null,
        RecordedAt = editor ? row.GetFieldValue<DateTimeOffset>(7) : null,
    };

    private static async Task<Dictionary<string, FactSource>> RecordSources(CatalogSnapshot snapshot, long[] records)
    {
        var rows = await snapshot.Connection.Query("""
            select r.id, s.key, s.name, s.license, r.external_id, b.release
            from catalog.record r join catalog.source s on s.key = r.source_key join catalog.batch b on b.id = r.batch_id
            where r.id = any($1)
            """, row => (Id: row.GetInt64(0).ToString(), Source: RecordSource(row)), snapshot.CancellationToken, records);
        return rows.ToDictionary(r => r.Id, r => r.Source);
    }

    private static FactSource RecordSource(NpgsqlDataReader row) => new()
    {
        Key = row.GetString(1),
        Name = row.GetString(2),
        License = row.GetString(3),
        ExternalId = row.GetString(4),
        Release = row.GetString(5),
    };

    private static async Task<IReadOnlyDictionary<Guid, (PlaceProfile Profile, bool Withdrawn)>> Profiles(
        CatalogSnapshot snapshot, IEnumerable<Guid> places, bool editor)
    {
        var rows = await snapshot.Connection.Query(
            "select id, revision, withdrawn, curated, conflicts, facts, position_doubt is not null from catalog.place where id = any($1)",
            row => (
                Id: row.GetGuid(0), Revision: row.GetInt64(1), Withdrawn: row.GetBoolean(2), Curated: row.GetBoolean(3),
                Conflicts: row.GetFieldValue<string[]>(4),
                Facts: row.GetFieldValue<JsonElement>(5).Deserialize<Dictionary<string, ResolvedFact>>(CatalogEngine.Json)!,
                Doubtful: row.GetBoolean(6)),
            snapshot.CancellationToken, places.Distinct().ToArray());
        if (rows.Count == 0)
        {
            return new Dictionary<Guid, (PlaceProfile, bool)>();
        }

        var origins = rows.SelectMany(r => r.Facts.Values).SelectMany(f => (f.Alternatives ?? []).Select(a => a.Origin).Prepend(f.Origin)).ToList();
        var entries = await EntrySources(snapshot, [.. origins.Where(o => o.Entry is not null).Select(o => Guid.Parse(o.Entry!)).Distinct()], editor);
        var records = await RecordSources(snapshot, [.. origins.Where(o => o.Record is not null).Select(o => long.Parse(o.Record!)).Distinct()]);
        FactSource Source(FactOrigin origin) => origin.Entry is not null ? entries[origin.Entry] : records[origin.Record!];

        return rows.ToDictionary(row => row.Id, row =>
        {
            JsonElement? Value(string attribute) => row.Facts.TryGetValue(attribute, out var fact) ? fact.Value : null;
            string? Text(string attribute) => Value(attribute)?.GetString();
            var position = Value(Attributes.Position)!.Value.Deserialize<Position>(CatalogEngine.Json);
            return (new PlaceProfile
            {
                Id = row.Id,
                Revision = row.Revision,
                Name = Text(Attributes.Name)!,
                Aliases = Value(Attributes.Aliases)?.Deserialize<string[]>(CatalogEngine.Json) ?? [],
                Category = Text(Attributes.Category)!,
                Features = Value(Attributes.Features)?.Deserialize<Feature[]>(CatalogEngine.Json) ?? [],
                Position = position,
                PositionDoubtful = row.Doubtful ? true : null,
                TimeZone = PlaceTime.Zone(position),
                Address = Value(Attributes.Address)?.Deserialize<Address>(CatalogEngine.Json),
                Website = Text(Attributes.Website),
                Phone = Text(Attributes.Phone),
                Email = Text(Attributes.Email),
                OperatingStatus = Text(Attributes.OperatingStatus) is { } status ? Status(status) : OperatingStatus.Unknown,
                OpeningHours = Value(Attributes.OpeningHours),
                VisitMinutes = Value(Attributes.VisitMinutes)?.GetInt32(),
                ShortDescription = Value(Attributes.ShortDescription)?.Deserialize<LocalizedText>(CatalogEngine.Json),
                Description = Text(Attributes.Description),
                Image = Value(Attributes.Image)?.Deserialize<Image>(CatalogEngine.Json),
                Curated = row.Curated,
                Conflicts = row.Conflicts,
                Facts = row.Facts.ToDictionary(f => f.Key, f => new Fact(
                    f.Value.Value,
                    f.Value.State == Gkp.Engine.FactState.Conflicting ? FactState.Conflicting : FactState.Known,
                    Source(f.Value.Origin),
                    [.. (f.Value.Alternatives ?? []).Select(a => new FactAlternative(a.Value, Source(a.Origin)))])),
            }, row.Withdrawn);
        });
    }

    private static OperatingStatus Status(string status) => status switch
    {
        "operational" => OperatingStatus.Operational,
        "temporarily_closed" => OperatingStatus.TemporarilyClosed,
        "permanently_closed" => OperatingStatus.PermanentlyClosed,
        _ => OperatingStatus.Unknown,
    };
}
