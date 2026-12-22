using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gkp.Import;

/// <summary>The tags of an object of OpenStreetMap that say something the catalog has an attribute for.</summary>
internal sealed partial class OsmTags(IReadOnlyDictionary<string, string> tags)
{
    private static readonly string[] AliasKeys = ["name:de", "name:en", "int_name", "alt_name", "short_name", "official_name"];

    /// <summary>
    /// As a key of its own: "disused=yes". In front of another key it says nothing about the place of today:
    /// a cafe with "disused:amenity=pub" was a pub before.
    /// </summary>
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

    internal string? OpeningHours => tags.GetValueOrDefault("opening_hours");

    /// <summary>The categories from general to specific, or null when nobody can visit it.</summary>
    /// <param name="kind">Of the object: a node, a way or a relation.</param>
    internal IReadOnlyList<string>? Category(string kind)
    {
        if (tags.GetValueOrDefault("access") is "private" or "no" || NotInUse.Any(state => tags.GetValueOrDefault(state, "no") != "no"))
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
            if (tag == "highway=pedestrian" && kind != "relation" && tags.GetValueOrDefault("area") != "yes")
            {
                continue;
            }

            // A district is the point where a map writes its name. An outline is the same district once more, or a housing estate.
            if (tag.StartsWith("place=", StringComparison.Ordinal) && tag != "place=square" && kind != "node")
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
    /// <param name="hasOwnArticle">No other object names the same article of Wikipedia.</param>
    internal Claims? ToClaims(Position position, IReadOnlyList<string> category, string? regionCountry, Schedule? openingHours, bool hasOwnArticle)
    {
        if (Cleaning.Name(tags.GetValueOrDefault("name")) is not { } name)
        {
            return null;
        }

        return new Claims
        {
            Name = name,
            Aliases = Cleaning.Aliases(name, [.. AliasKeys.SelectMany(key => List(key)), hasOwnArticle ? ArticleTitle : null]),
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

    /// <summary>What most people call the place, whatever its full name is. Null for a list or a chapter.</summary>
    private string? ArticleTitle =>
        Article().Match(tags.GetValueOrDefault("wikipedia") ?? "") is { Success: true } article ? article.Groups["title"].Value.Replace('_', ' ') : null;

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

    // Without the addition that only tells articles apart: "de:Urania (Wien)".
    [GeneratedRegex(@"^[a-z-]{2,12}:(?!List of |Liste )(?<title>[^#:/]+?)(?:[ _]\([^()]*\))?$")]
    private static partial Regex Article();

    private static List<string> LoadVisitable()
    {
        using var file = typeof(OsmTags).Assembly.GetManifestResourceStream("source-categories.json")!;
        using var categories = JsonDocument.Parse(file);
        return [.. categories.RootElement.GetProperty("osm").EnumerateObject().Select(category => category.Name)];
    }
}
