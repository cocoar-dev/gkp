namespace Gkp.Platform.Catalog;

/// <summary>The steps of a change that take a place out of the catalog. Whoever takes them checks before whether they may.</summary>
internal static class PlaceStates
{
    /// <summary>Lets a place that is not merged redirect to another one that is not merged either.</summary>
    public static async Task Merge(this CatalogChange change, Guid id, Guid into)
    {
        // Places merged into this one move along, so that a redirect never needs a second step.
        var moved = await change.Connection.Query(
            "update catalog.place set merged_into = $2, revision = $3 where id = $1 or merged_into = $1 returning id",
            row => row.GetGuid(0), change.CancellationToken, id, into, change.Revision);
        await change.Connection.Execute(
            "update catalog.place_merge set until_revision = $2 where target = $1 and until_revision is null",
            change.CancellationToken, id, change.Revision);
        await change.Connection.Execute(
            "insert into catalog.place_merge (merged, target, from_revision) select unnest($1::uuid[]), $2, $3",
            change.CancellationToken, moved.ToArray(), into, change.Revision);
        change.Affect(id, into);
    }

    public static Task<int> SetWithdrawn(this CatalogChange change, Guid id, bool withdrawn) =>
        change.Connection.Execute(
            "update catalog.place set withdrawn = $2, revision = $3 where id = $1", change.CancellationToken, id, withdrawn, change.Revision);
}
