using DuckDB.NET.Data;

namespace Gkp.Import.Tests;

/// <summary>Synthetic places in the columns of an Overture release.</summary>
internal static class Files
{
    internal static readonly Bounds Area = new(10, 50, 11, 51);

    /// <param name="rows">Rows in the order of the columns id, x, y and so on, as SQL.</param>
    internal static string Write(string rows)
    {
        var path = Path.Combine(Path.GetTempPath(), $"gkp-import-{Guid.NewGuid():N}.parquet");
        using var connection = new DuckDBConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            copy (
              select id, ('POINT (' || x || ' ' || y || ')')::geometry as geometry, confidence::double as confidence,
                websites::varchar[] as websites, emails::varchar[] as emails, phones::varchar[] as phones,
                addresses::struct(freeform varchar, locality varchar, postcode varchar, region varchar, country varchar)[] as addresses,
                names::struct("primary" varchar, common map(varchar, varchar), rules struct(variant varchar, "value" varchar)[]) as names,
                sources::struct(property varchar, dataset varchar, license varchar, record_id varchar)[] as sources,
                operating_status::varchar as operating_status,
                taxonomy::struct("primary" varchar, hierarchy varchar[], alternates varchar[]) as taxonomy,
                {'{'}xmin: x::double, ymin: y::double, xmax: x::double, ymax: y::double{'}'} as bbox
              from (values {rows})
                as place(id, x, y, confidence, websites, emails, phones, addresses, names, sources, operating_status, taxonomy)
            ) to '{path}' (format parquet)
            """;
        command.ExecuteNonQuery();
        return path;
    }

    internal static string Named(string id, double x, double y, string name) =>
        FormattableString.Invariant($"""
            ('{id}', {x}, {y}, 0.5, null, null, null, null, {'{'}'primary': '{name}', 'common': null, 'rules': null{'}'},
             [{'{'}'property': '', 'dataset': 'meta', 'license': 'CDLA-Permissive-2.0', 'record_id': '1'{'}'}], null, null)
            """);
}
