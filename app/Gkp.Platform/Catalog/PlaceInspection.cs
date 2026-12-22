using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;
using Npgsql;

namespace Gkp.Platform.Catalog;

/// <summary>Where the facts of a place are from and how they changed, for editors.</summary>
public sealed class PlaceInspection(CatalogReader catalog, PlaceReader places)
{
    // Asked with the identifier of a merged place, both answers are about that place itself.
    private const string Members = "(select id from catalog.place where id = $1 or merged_into = $1)";

    /// <summary>The columns of <see cref="Record"/>.</summary>
    internal const string RecordColumns = """
        r.id, r.place_id, s.key, s.name, r.external_id, b.release, r.region, r.confidence, r.claims,
        r.link_kind, r.link_by, r.link_evidence, r.missing_since is not null
        """;

    internal const string RecordTables = """
        catalog.record r join catalog.source s on s.key = r.source_key join catalog.batch b on b.id = r.batch_id
        """;

    internal static RecordInfo Record(NpgsqlDataReader row) => new(
        row.GetInt64(0), row.IsDBNull(1) ? null : row.GetGuid(1), row.GetString(2), row.GetString(3), row.GetString(4), row.GetString(5), row.GetString(6),
        row.IsDBNull(7) ? null : row.GetFloat(7),
        Claims(row.GetFieldValue<JsonElement>(8)),
        row.Optional<string>(9), row.Optional<string>(10),
        row.IsDBNull(11) ? null : row.GetFieldValue<JsonElement>(11).Deserialize<Evidence[]>(CatalogEngine.Json),
        row.GetBoolean(12));

    internal static Dictionary<string, JsonElement> Claims(JsonElement claims) => claims.EnumerateObject().ToDictionary(c => c.Name, c => c.Value);

    public Task<PlaceSources> Sources(Guid id, CancellationToken cancellationToken) => catalog.Read(async snapshot =>
    {
        await RequirePlace(snapshot, id);
        var entries = await snapshot.Connection.Query($"""
            select id, place_id, attribute, value, recorded_revision, retracted_by, retracted_revision
            from catalog.entry where place_id in {Members}
            order by attribute, recorded_revision desc, id desc
            """, row => (
                Id: row.GetGuid(0), Place: row.GetGuid(1), Attribute: row.GetString(2), Value: row.GetFieldValue<JsonElement>(3),
                Recorded: row.GetInt64(4), RetractedBy: row.Optional<string>(5), Retracted: row.IsDBNull(6) ? (long?)null : row.GetInt64(6)),
            snapshot.CancellationToken, id);
        var origins = await PlaceReader.EntrySources(snapshot, [.. entries.Select(e => e.Id)], editor: true);

        var records = await snapshot.Connection.Query($"""
            select {RecordColumns}
            from {RecordTables}
            where r.place_id in {Members}
            order by s.key, r.id
            """, Record, snapshot.CancellationToken, id);

        var merged = await snapshot.Connection.Query(
            "select id from catalog.place where merged_into = $1 order by name, id", row => row.GetGuid(0), snapshot.CancellationToken, id);
        var summaries = await places.Summaries(snapshot, merged);
        return new PlaceSources(
            [.. entries.Select(e => new EntryInfo(e.Id, e.Place, e.Attribute, e.Value, origins[e.Id.ToString()], e.Recorded, e.RetractedBy, e.Retracted))],
            records,
            [.. merged.Select(m => summaries[m])]);
    }, cancellationToken);

    public Task<IReadOnlyList<HistoryItem>> History(Guid id, CancellationToken cancellationToken) => catalog.Read(async snapshot =>
    {
        await RequirePlace(snapshot, id);
        var states = await snapshot.Connection.Query("""
            select v.id, v.created_at, v.actor, v.action, v.note, state.withdrawn, state.merged_into, state.facts
            from (
              select from_revision, withdrawn, merged_into, facts from catalog.place_history where place_id = $1
              union all
              select revision, withdrawn, merged_into, facts from catalog.place where id = $1) state
            join catalog.revision v on v.id = state.from_revision
            order by v.id
            """, row => (
                Item: new HistoryItem(row.GetInt64(0), row.GetFieldValue<DateTimeOffset>(1), row.GetString(2), row.GetString(3), row.Optional<string>(4), []),
                Values: Values(row.GetBoolean(5), row.IsDBNull(6) ? null : row.GetGuid(6), row.GetFieldValue<JsonElement>(7))),
            snapshot.CancellationToken, id);

        var history = new List<HistoryItem>(states.Count);
        var before = new SortedDictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (item, after) in states)
        {
            history.Add(item with
            {
                Changes = [.. before.Keys.Union(after.Keys).Order(StringComparer.Ordinal)
                    .Select(a => new HistoryChange(a, Find(before, a), Find(after, a)))
                    .Where(c => c is not { Before: { } old, After: { } now } || !JsonElement.DeepEquals(old, now))],
            });
            before = after;
        }

        history.Reverse();
        return (IReadOnlyList<HistoryItem>)history;
    }, cancellationToken);

    /// <summary>The published values and, where they apply, <c>withdrawn</c> and <c>merged_into</c>.</summary>
    private static SortedDictionary<string, JsonElement> Values(bool withdrawn, Guid? mergedInto, JsonElement facts)
    {
        var values = new SortedDictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var fact in facts.EnumerateObject())
        {
            values[fact.Name] = fact.Value.GetProperty("value");
        }

        if (withdrawn)
        {
            values["withdrawn"] = JsonSerializer.SerializeToElement(true);
        }

        if (mergedInto is { } target)
        {
            values["merged_into"] = JsonSerializer.SerializeToElement(target);
        }

        return values;
    }

    private static JsonElement? Find(SortedDictionary<string, JsonElement> values, string attribute) =>
        values.TryGetValue(attribute, out var value) ? value : null;

    private static async Task RequirePlace(CatalogSnapshot snapshot, Guid id)
    {
        if (!await snapshot.Connection.Scalar<bool>("select exists (select from catalog.place where id = $1)", snapshot.CancellationToken, id))
        {
            throw ProblemException.NotFound($"There is no place {id}.");
        }
    }
}
