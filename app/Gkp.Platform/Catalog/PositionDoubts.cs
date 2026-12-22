using Gkp.Engine;
using NpgsqlTypes;

namespace Gkp.Platform.Catalog;

/// <summary>
/// Judges whether places are where they are said to be. That depends on other places, so it follows once all places of a
/// change are derived: on where the postcode is, and on the confirmed place of the same name.
/// </summary>
internal sealed class PositionDoubts(CatalogEngine engine, Reference reference)
{
    private const int BlockSize = 5_000;

    private const string Active = "merged_into is null and not withdrawn";
    private const string Country = "facts #>> '{address,value,country}'";
    private const string Postcode = "facts #>> '{address,value,postcode}'";

    /// <summary>What every place has. Anything else is a sign that somebody knows the place itself.</summary>
    private static readonly string[] Common =
    [
        Attributes.Name, Attributes.Aliases, Attributes.Category, Attributes.Position, Attributes.OperatingStatus, Attributes.Address,
    ];

    /// <summary>
    /// Whether a place is compared by its name: one that tells others where the name belongs, or one without a street, which
    /// may be a wrong copy of it. Branches of a shop have the same name for a good reason.
    /// </summary>
    internal bool ComparesNames(string category, bool confirmed, bool hasStreet) =>
        (confirmed || !hasStreet) && reference.Kind(category) is not null && !reference.IsTenant(category);

    internal async Task Judge(CatalogChange change, Guid[] places)
    {
        await Execute(change, "create temporary table if not exists in_question (id uuid primary key) on commit drop");
        await Execute(change, "truncate in_question");
        // A place that is confirmed now casts doubt on others that only have its name. The lateral joins look up every
        // place in an index, for the same reason as those of the resolver.
        await Execute(change, $"""
            insert into in_question
            select unnest($1::uuid[])
            union
            select o.id
            from unnest($1::uuid[]) asked (id) join catalog.place p on p.id = asked.id
              cross join lateral (
                select id from catalog.place where core_names && p.core_names and core_names <> '{"{}"}' and {Active} and not confirmed offset 0) o
            where p.core_names <> '{"{}"}' and p.confirmed
            """, places);
        await Execute(change, """
            update catalog.place p set position_doubt = null
            from in_question j where p.id = j.id and p.position_doubt is not null and (p.confirmed or p.withdrawn or p.merged_into is not null)
            """);
        await Execute(change, "analyze in_question");
        await LocatePostcodes(change);
        for (var last = Guid.Empty; ;)
        {
            var block = await Load(change, last);
            if (block.Count == 0)
            {
                return;
            }

            last = block[^1].Id;
            var changed = block.Zip(engine.Doubt([.. block.Select(p => p.Request)]), (p, doubt) => (p.Id, p.Before, Now: Name(doubt)))
                .Where(p => p.Before != p.Now).ToArray();
            if (changed.Length > 0)
            {
                await Execute(change, """
                    update catalog.place p set position_doubt = d.doubt from unnest($1::uuid[], $2::text[]) d (id, doubt) where p.id = d.id
                    """, changed.Select(p => p.Id).ToArray(), changed.Select(p => p.Now).ToArray());
            }
        }
    }

    /// <summary>The middle of every postcode that the places have, and how far from it most of its places are.</summary>
    private static async Task LocatePostcodes(CatalogChange change)
    {
        await Execute(change, """
            create temporary table if not exists postcode (
              country text, code text, lat float8 not null, lon float8 not null, metres float8 not null, places int not null, primary key (country, code)
            ) on commit drop
            """);
        await Execute(change, "truncate postcode");
        await Execute(change, $"""
            with asked as (
              select distinct p.{Country} as country, p.{Postcode} as code
              from in_question j join catalog.place p on p.id = j.id where not p.confirmed),
            located as (
              select a.country, a.code, p.position
              from asked a cross join lateral (
                select position from catalog.place where {Country} = a.country and {Postcode} = a.code and {Active} offset 0) p),
            middle as (
              select country, code, count(*)::int as places,
                percentile_cont(0.5) within group (order by st_y(position::geometry)) as lat,
                percentile_cont(0.5) within group (order by st_x(position::geometry)) as lon
              from located group by country, code)
            insert into postcode
            select m.country, m.code, m.lat, m.lon,
              percentile_cont(0.5) within group (order by st_distance(l.position, st_setsrid(st_makepoint(m.lon, m.lat), 4326)::geography)), m.places
            from middle m join located l on l.country = m.country and l.code = m.code
            group by m.country, m.code, m.lat, m.lon, m.places
            """);
        await Execute(change, "analyze postcode");
    }

    private Task<List<(Guid Id, string? Before, DoubtRequest Request)>> Load(CatalogChange change, Guid after) => change.Connection.QueryLong($"""
        select p.id, p.position_doubt, p.category, st_y(p.position::geometry), st_x(p.position::geometry), p.facts #>> '{"{address,value,street}"}',
          p.facts - $3::text[] <> '{"{}"}', c.lat, c.lon, c.metres, c.places, k.categories, k.lats, k.lons
        from (
            select j.id from in_question j join catalog.place p on p.id = j.id
            where j.id > $1 and not p.confirmed and p.merged_into is null and not p.withdrawn
            order by j.id limit $2) j
          join catalog.place p on p.id = j.id
          left join postcode c on c.country = p.{Country} and c.code = p.{Postcode}
          cross join lateral (
            select array_agg(category) as categories, array_agg(st_y(position::geometry)) as lats, array_agg(st_x(position::geometry)) as lons
            from catalog.place where p.core_names <> '{"{}"}' and core_names && p.core_names and core_names <> '{"{}"}' and {Active} and confirmed) k
        order by p.id
        """, row =>
        {
            var category = row.GetString(2);
            var namesakes = row.IsDBNull(11) ? [] : row.GetFieldValue<string[]>(11)
                .Zip(row.GetFieldValue<double[]>(12), row.GetFieldValue<double[]>(13))
                .Select(k => new DoubtNamesake(k.Second, k.Third, reference.Kind(k.First), reference.IsSpacious(k.First)));
            return (row.GetGuid(0), row.Optional<string>(1), new DoubtRequest(
                new(row.GetDouble(3), row.GetDouble(4)), reference.Kind(category), reference.IsSpacious(category), row.Optional<string>(5), row.GetBoolean(6),
                row.IsDBNull(7) ? null : new(row.GetDouble(7), row.GetDouble(8), row.GetDouble(9), row.GetInt32(10)), [.. namesakes]));
        }, change.CancellationToken, after, BlockSize, Common);

    /// <summary>As the database has it.</summary>
    private static string? Name(PositionDoubt? doubt) => doubt switch
    {
        null => null,
        PositionDoubt.Address => "address",
        PositionDoubt.OnlyName => "only_name",
        _ => "namesake",
    };

    private static Task<int> Execute(CatalogChange change, string sql, params object?[] values) =>
        change.Connection.ExecuteLong(sql, change.CancellationToken, values);
}
