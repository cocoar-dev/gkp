using System.Text.Json;
using Gkp.Engine;
using Npgsql;

namespace Gkp.Platform.Catalog;

/// <summary>What the engine compares: a place by its facts, a record by its claims.</summary>
internal static class PlaceDescriptions
{
    /// <summary>The number of columns that <see cref="Read"/> takes.</summary>
    public const int Columns = 9;

    /// <summary>The columns of <see cref="Read"/> for a place <c>p</c>.</summary>
    public const string OfFacts = """
        p.name, p.facts #> '{aliases,value}', st_y(p.position::geometry), st_x(p.position::geometry), p.category,
        p.facts #>> '{address,value,street}', p.facts #>> '{address,value,locality}', p.facts #>> '{website,value}', p.facts #>> '{phone,value}'
        """;

    /// <summary>The columns of <see cref="Read"/> for the claims of a table.</summary>
    public static string OfClaims(string table) => $$"""
        {{table}}.claims ->> 'name', {{table}}.claims -> 'aliases',
        ({{table}}.claims #>> '{position,lat}')::float8, ({{table}}.claims #>> '{position,lon}')::float8, {{table}}.claims ->> 'category',
        {{table}}.claims #>> '{address,street}', {{table}}.claims #>> '{address,locality}', {{table}}.claims ->> 'website', {{table}}.claims ->> 'phone'
        """;

    /// <param name="id">Only for a candidate.</param>
    public static MatchCandidate Read(NpgsqlDataReader row, int first, Reference reference, string id = "")
    {
        var category = row.Optional<string>(first + 4);
        return new()
        {
            Id = id,
            Name = row.GetString(first),
            Aliases = row.IsDBNull(first + 1) ? [] : row.GetFieldValue<JsonElement>(first + 1).Deserialize<string[]>()!,
            Position = new(row.GetDouble(first + 2), row.GetDouble(first + 3)),
            Category = category,
            CategoryGroup = reference.Kind(category),
            Spacious = reference.IsSpacious(category),
            Area = reference.IsArea(category),
            Tenant = reference.IsTenant(category),
            Street = row.Optional<string>(first + 5),
            Locality = row.Optional<string>(first + 6),
            Website = row.Optional<string>(first + 7),
            Phone = row.Optional<string>(first + 8),
        };
    }
}
