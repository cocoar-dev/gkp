using System.Text.Json;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;

namespace Gkp.Platform.Editing;

/// <summary>What a person does to a place. Each method is one change of the catalog.</summary>
public sealed class PlaceEditor(CatalogWriter writer, Attributes attributes, TimeProvider clock)
{
    private const int MaxNote = 1_000;

    /// <returns>The identifier of the new place.</returns>
    public Task<Guid> Create(string actor, CreatePlace request, CancellationToken cancellationToken)
    {
        var entries = Check(request.Entries);
        foreach (var attribute in Attributes.Required.Where(a => entries.All(e => e.Attribute != a)))
        {
            throw ProblemException.Invalid($"A new place needs '{attribute}'.");
        }

        return writer.Write(new(actor, "create"), async change =>
        {
            var place = Guid.CreateVersion7(change.Now);
            await Insert(change, actor, place, entries);
            return place;
        }, cancellationToken);
    }

    public Task Edit(string actor, Guid id, EditPlace request, CancellationToken cancellationToken)
    {
        var entries = Check(request.Entries ?? []);
        var retract = (request.Retract ?? []).Distinct().ToArray();
        if (entries.Count + retract.Length == 0)
        {
            throw ProblemException.Invalid("There is nothing to change.");
        }

        if (retract.FirstOrDefault(a => !Attributes.All.Contains(a) || entries.Any(e => e.Attribute == a)) is { } wrong)
        {
            throw ProblemException.Invalid($"'{wrong}' cannot be retracted: it is no attribute or gets a new value as well.");
        }

        return writer.Write(new(actor, "edit", Note(request.Note)), async change =>
        {
            RequireCurrent(await Unmerged(change, id), request.ExpectedRevision);
            await Retract(change, actor, "place_id = $3 and attribute = any($4)", id, entries.Select(e => e.Attribute).ToArray());
            await Insert(change, actor, id, entries);

            // An entry of a place merged into this one would otherwise take the place of the retracted one.
            var retracted = await Retract(
                change, actor, "place_id in (select id from catalog.place where id = $3 or merged_into = $3) and attribute = any($4)", id, retract);
            if (retract.Except(retracted).FirstOrDefault() is { } missing)
            {
                throw ProblemException.Conflict($"There is no entry for '{missing}' to retract.");
            }

            return true;
        }, cancellationToken);
    }

    public Task Withdraw(string actor, Guid id, ChangePlaceState request, CancellationToken cancellationToken) =>
        SetWithdrawn(actor, "withdraw", id, request, withdrawn: true, cancellationToken);

    public Task Reinstate(string actor, Guid id, ChangePlaceState request, CancellationToken cancellationToken) =>
        SetWithdrawn(actor, "reinstate", id, request, withdrawn: false, cancellationToken);

    public Task Merge(string actor, Guid id, MergePlace request, CancellationToken cancellationToken) =>
        writer.Write(new(actor, "merge", Note(request.Note)), async change =>
        {
            if (id == request.Into)
            {
                throw ProblemException.Conflict("A place cannot be merged into itself.");
            }

            var place = await Unmerged(change, id);
            RequireCurrent(place, request.ExpectedRevision);
            var target = await Find(change, request.Into) ?? throw ProblemException.Conflict($"There is no place {request.Into} to merge into.");
            if (place.Withdrawn || target.Withdrawn || target.MergedInto is not null)
            {
                throw ProblemException.Conflict("Only active places can be merged.");
            }

            // Places merged into this one move along, so that a redirect never needs a second step.
            var moved = await change.Connection.Query(
                "update catalog.place set merged_into = $2, revision = $3 where id = $1 or merged_into = $1 returning id",
                row => row.GetGuid(0), change.CancellationToken, id, request.Into, change.Revision);
            await change.Connection.Execute(
                "update catalog.place_merge set until_revision = $2 where target = $1 and until_revision is null",
                change.CancellationToken, id, change.Revision);
            await change.Connection.Execute(
                "insert into catalog.place_merge (merged, target, from_revision) select unnest($1::uuid[]), $2, $3",
                change.CancellationToken, moved.ToArray(), request.Into, change.Revision);
            change.Affect(id, request.Into);
            return true;
        }, cancellationToken);

    /// <summary>
    /// Expects the revision of the place that <paramref name="id"/> redirects to. That is the one a client sees,
    /// and the one that loses what the merged place contributed.
    /// </summary>
    public Task Unmerge(string actor, Guid id, ChangePlaceState request, CancellationToken cancellationToken) =>
        writer.Write(new(actor, "unmerge", Note(request.Note)), async change =>
        {
            var place = await Find(change, id) ?? throw Unknown(id);
            if (place.MergedInto is not { } target)
            {
                throw ProblemException.Conflict("The place is not merged.");
            }

            RequireCurrent((await Find(change, target))!, request.ExpectedRevision);
            await change.Connection.Execute(
                "update catalog.place set merged_into = null, revision = $2 where id = $1", change.CancellationToken, id, change.Revision);
            await change.Connection.Execute(
                "update catalog.place_merge set until_revision = $2 where merged = $1 and until_revision is null",
                change.CancellationToken, id, change.Revision);
            change.Affect(id, target);
            return true;
        }, cancellationToken);

    /// <summary>Ends the entries whose time is over, so that the sources decide again.</summary>
    /// <returns>The number of entries.</returns>
    public Task<int> Expire(CancellationToken cancellationToken) =>
        writer.Write(new("system", "expire"), async change =>
            (await Retract(change, "system", "valid_until <= $3", change.Now)).Count, cancellationToken, wait: true);

    private Task SetWithdrawn(
        string actor, string action, Guid id, ChangePlaceState request, bool withdrawn, CancellationToken cancellationToken) =>
        writer.Write(new(actor, action, Note(request.Note)), async change =>
        {
            var place = await Unmerged(change, id);
            RequireCurrent(place, request.ExpectedRevision);
            if (place.Withdrawn == withdrawn)
            {
                throw ProblemException.Conflict(withdrawn ? "The place is withdrawn already." : "The place is not withdrawn.");
            }

            return await change.Connection.Execute(
                "update catalog.place set withdrawn = $2, revision = $3 where id = $1",
                change.CancellationToken, id, withdrawn, change.Revision);
        }, cancellationToken);

    /// <summary>Checks everything that needs no database, before the change waits for its turn.</summary>
    private List<EntryInput> Check(IReadOnlyList<EntryInput> entries)
    {
        if (entries.Select(e => e.Attribute).Distinct().Count() != entries.Count)
        {
            throw ProblemException.Invalid("Each attribute can have one entry only.");
        }

        return [.. entries.Select(entry =>
        {
            if (entry.ValidUntil <= clock.GetUtcNow())
            {
                throw ProblemException.Invalid($"The entry for '{entry.Attribute}' would be over already.");
            }

            var origin = entry.Origin;
            return entry with
            {
                Value = attributes.Check(entry.Attribute, entry.Value),
                Origin = origin is null ? null : new(
                    string.IsNullOrWhiteSpace(origin.Url) ? null : Attributes.CheckWebsite("origin.url", Attributes.Text("origin.url", origin.Url, 2_000)),
                    string.IsNullOrWhiteSpace(origin.Note) ? null : Attributes.Text("origin.note", origin.Note, MaxNote, multiline: true),
                    origin.ObservedOn),
            };
        })];
    }

    private static string? Note(string? note) =>
        string.IsNullOrWhiteSpace(note) ? null : Attributes.Text("note", note, MaxNote, multiline: true);

    private static async Task Insert(CatalogChange change, string actor, Guid place, IReadOnlyList<EntryInput> entries)
    {
        foreach (var entry in entries)
        {
            await change.Connection.Execute("""
                insert into catalog.entry (id, place_id, attribute, value, pinned, valid_until, known,
                  origin_url, origin_note, observed_on, recorded_by, recorded_revision)
                select $1, $2, $3, $4::jsonb, $5, $6, coalesce(jsonb_object_agg(source_key, claimed), '{}'), $7, $8, $9, $10, $11
                from (
                  select r.source_key, jsonb_agg(distinct r.claims -> $3) as claimed
                  from catalog.record r join catalog.place p on p.id = r.place_id
                  where (p.id = $2 or p.merged_into = $2) and jsonb_typeof(r.claims -> $3) <> 'null'
                  group by r.source_key) known
                """, change.CancellationToken,
                Guid.CreateVersion7(change.Now), place, entry.Attribute, entry.Value.GetRawText(), entry.Pinned, entry.ValidUntil?.ToUniversalTime(),
                entry.Origin?.Url, entry.Origin?.Note, entry.Origin?.ObservedOn, actor, change.Revision);
        }

        change.Affect(place);
    }

    /// <returns>The attributes that had an entry.</returns>
    private static async Task<IReadOnlyList<string>> Retract(CatalogChange change, string actor, string condition, params object[] values)
    {
        var retracted = await change.Connection.Query($"""
            update catalog.entry set retracted_by = $1, retracted_revision = $2
            where retracted_revision is null and {condition}
            returning place_id, attribute
            """, row => (Place: row.GetGuid(0), Attribute: row.GetString(1)), change.CancellationToken, [actor, change.Revision, .. values]);
        change.Affect(retracted.Select(r => r.Place));
        return [.. retracted.Select(r => r.Attribute)];
    }

    private static async Task<PlaceState> Unmerged(CatalogChange change, Guid id)
    {
        var place = await Find(change, id) ?? throw Unknown(id);
        return place.MergedInto is { } target
            ? throw ProblemException.Conflict($"The place was merged into {target}. Change that one, or undo the merge.")
            : place;
    }

    private static async Task<PlaceState?> Find(CatalogChange change, Guid id) =>
        (await change.Connection.Query(
            "select revision, withdrawn, merged_into from catalog.place where id = $1",
            row => new PlaceState(row.GetInt64(0), row.GetBoolean(1), row.IsDBNull(2) ? null : row.GetGuid(2)),
            change.CancellationToken, id)).SingleOrDefault();

    private static void RequireCurrent(PlaceState place, long expectedRevision)
    {
        if (place.Revision != expectedRevision)
        {
            throw ProblemException.RevisionChanged();
        }
    }

    private static ProblemException Unknown(Guid id) => ProblemException.NotFound($"There is no place {id}.");

    private sealed record PlaceState(long Revision, bool Withdrawn, Guid? MergedInto);
}
