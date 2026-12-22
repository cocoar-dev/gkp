using System.Text.Json;

namespace Gkp.Import;

/// <summary>The tags of an object of OpenStreetMap that say something the catalog has an attribute for.</summary>
internal sealed class OsmTags(IReadOnlyDictionary<string, string> tags)
{
    private static readonly string[] AliasKeys = ["name:de", "name:en", "int_name", "alt_name", "short_name", "official_name"];

    /// <summary>As a key of its own, or in front of the key it holds for: "disused=yes", "disused:amenity=pub".</summary>
    private static readonly string[] NotInUse =
        ["disused", "abandoned", "demolished", "razed", "removed", "destroyed", "closed", "construction", "proposed", "planned"];

    /// <summary>Where the number of a house stands before the street.</summary>
    private static readonly string[] NumberFirst = ["AU", "CA", "FR", "GB", "IE", "LU", "NZ", "US"];

    /// <summary>Tags too general to choose by, with the key that says what it is. A memorial may be a statue or a plaque.</summary>
    private static readonly Dictionary<string, string> Refinements = new() { ["historic=memorial"] = "memorial", ["tourism=information"] = "information" };

    /// <summary>
    /// The tags of places somebody can visit. These are the ones the catalog has a category for. When an object has
    /// several, the first in the file says best what it is: a church that is an attraction too is a church.
    /// </summary>
    internal static IReadOnlyList<string> Visitable { get; } = LoadVisitable();

    /// <summary>The keys of <see cref="Visitable"/>.</summary>
    private static readonly string[] Keys = [.. Visitable.Select(tag => tag[..tag.IndexOf('=', StringComparison.Ordinal)]).Distinct()];

    internal string? OpeningHours => tags.GetValueOrDefault("opening_hours");

    /// <summary>The categories from general to specific, or null when nobody can visit it.</summary>
    internal IReadOnlyList<string>? Category(bool isRelation)
    {
        if (tags.GetValueOrDefault("access") is "private" or "no"
            || NotInUse.Any(state => tags.GetValueOrDefault(state, "no") != "no" || Keys.Any(key => tags.ContainsKey($"{state}:{key}"))))
        {
            return null;
        }

        foreach (var tag in Visitable)
        {
            var general = Refinements.FirstOrDefault(refinement => tag.StartsWith($"{refinement.Value}=", StringComparison.Ordinal)).Key;
            if (!Has(tag) || (general is not null && !Has(general)) || (Refinements.TryGetValue(tag, out var refined) && tags.ContainsKey(refined)))
            {
                continue;
            }

            // A square, not a street for pedestrians.
            if (tag == "highway=pedestrian" && !isRelation && tags.GetValueOrDefault("area") != "yes")
            {
                continue;
            }

            var top = general ?? tag;
            var key = top[..top.IndexOf('=', StringComparison.Ordinal)];
            return general is null ? [key, tag] : [key, general, tag];
        }

        return null;
    }

    /// <summary>Null without a name the catalog can hold.</summary>
    /// <param name="regionCountry">Only says how the address is written when the object does not name its country.</param>
    internal Claims? ToClaims(Position position, IReadOnlyList<string> category, string? regionCountry, Schedule? openingHours)
    {
        if (Cleaning.Name(tags.GetValueOrDefault("name")) is not { } name)
        {
            return null;
        }

        return new Claims
        {
            Name = name,
            Aliases = Cleaning.Aliases(name, AliasKeys.SelectMany(key => List(key))),
            SourceCategory = category,
            Position = position,
            Address = Cleaning.Address(
                Street(regionCountry), tags.GetValueOrDefault("addr:postcode"), tags.GetValueOrDefault("addr:city"),
                tags.GetValueOrDefault("addr:state"), tags.GetValueOrDefault("addr:country")),
            Website = Cleaning.Website(List("website", "contact:website")),
            Email = Cleaning.Email(List("email", "contact:email")),
            Phone = Cleaning.Phone(List("phone", "contact:phone")),
            OpeningHours = openingHours,
            SourceWikidata = Cleaning.Clean(tags.GetValueOrDefault("wikidata")),
            SourceWikipedia = Cleaning.Clean(tags.GetValueOrDefault("wikipedia")),
            SourceDatasets = [new SourceDataset("OpenStreetMap", "ODbL-1.0")],
        };
    }

    private string? Street(string? regionCountry)
    {
        // Villages without names of streets number the houses of the place.
        var street = Cleaning.Clean(tags.GetValueOrDefault("addr:street") ?? tags.GetValueOrDefault("addr:place"));
        var number = Cleaning.Clean(tags.GetValueOrDefault("addr:housenumber"));
        var country = tags.GetValueOrDefault("addr:country")?.ToUpperInvariant() ?? regionCountry;
        return street is null || number is null ? street
            : NumberFirst.Contains(country) ? $"{number} {street}"
            : $"{street} {number}";
    }

    private bool Has(string tag)
    {
        var separator = tag.IndexOf('=', StringComparison.Ordinal);
        return List(tag[..separator]).Contains(tag[(separator + 1)..]);
    }

    /// <summary>A semicolon separates several values.</summary>
    private IEnumerable<string> List(params string[] keys) =>
        keys.SelectMany(key => tags.GetValueOrDefault(key)?.Split(';', StringSplitOptions.TrimEntries) ?? []);

    private static List<string> LoadVisitable()
    {
        using var file = typeof(OsmTags).Assembly.GetManifestResourceStream("source-categories.json")!;
        using var categories = JsonDocument.Parse(file);
        return [.. categories.RootElement.GetProperty("osm").EnumerateObject().Select(category => category.Name)];
    }
}
