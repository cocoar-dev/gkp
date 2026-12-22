using Gkp.Platform.Api;

namespace Gkp.Platform.Catalog;

/// <summary>Where the facts of the catalog can be from, and how to name it.</summary>
internal static class CatalogSources
{
    public static async Task<IReadOnlyList<SourceInfo>> Sources(this CatalogSnapshot snapshot) =>
        [PlaceReader.Editorial, .. await snapshot.Connection.Query(
            "select key, name, license, license_url, attribution from catalog.source order by key",
            row => new SourceInfo(row.GetString(0), row.GetString(1), row.GetString(2), row.Optional<string>(3), row.Optional<string>(4)),
            snapshot.CancellationToken)];
}
