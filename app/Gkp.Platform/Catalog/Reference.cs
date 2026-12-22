using System.Collections.Frozen;
using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;

namespace Gkp.Platform.Catalog;

/// <summary>The categories of the catalog, from <c>database/reference</c>.</summary>
public sealed class Reference
{
    /// <summary>Below this weight hardly any traveller looks for the category, so only a search by text shows it.</summary>
    private const double RelevantForTravel = 0.2;

    /// <summary>The category of a place whose kind nobody knows.</summary>
    public const string Unknown = "other";

    /// <summary>The group of what fits nowhere else.</summary>
    private const string Rest = "other";

    private readonly FrozenDictionary<string, CategoryInfo> _categories;
    private readonly FrozenSet<string> _spacious;
    private readonly FrozenSet<string> _tenants;
    private readonly FrozenDictionary<string, string[]> _groups;
    private readonly FrozenDictionary<string, string[]> _named;
    private readonly Dictionary<string, Dictionary<string, string>> _sources;

    public Reference(CatalogEngine engine)
    {
        var file = Load<ReferenceFile>("categories");
        _sources = Load<Dictionary<string, Dictionary<string, string>>>("source-categories");
        Groups = file.Groups;
        var emoji = file.Groups.ToDictionary(g => g.Key, g => g.Emoji);
        Categories = [.. file.Categories.Select(c => new CategoryInfo(c.Key, c.Group, c.Weight, c.En, c.De, c.Emoji ?? emoji[c.Group]))];
        _categories = Categories.ToFrozenDictionary(c => c.Key);
        _groups = Categories.GroupBy(c => c.Group).ToFrozenDictionary(g => g.Key, g => g.Select(c => c.Key).ToArray());
        _spacious = file.Categories.Where(c => c.Spacious).Select(c => c.Key).ToFrozenSet();
        _tenants = file.Categories.Where(c => c.Tenant).Select(c => c.Key).ToFrozenSet();
        Relevant = [.. Categories.Where(c => c.Weight >= RelevantForTravel).Select(c => c.Key)];

        var names = Categories.SelectMany(c => Names(c.En, c.De).Select(name => (Name: name, Categories: new[] { c.Key })))
            .Concat(Groups.SelectMany(g => Names(g.En, g.De).Select(name => (Name: name, Categories: _groups[g.Key]))));
        _named = names.SelectMany(n => engine.Keys(n.Name).Select(key => (Key: key, n.Categories)))
            .GroupBy(n => n.Key)
            .ToFrozenDictionary(n => n.Key, n => n.SelectMany(x => x.Categories).Distinct().ToArray());
    }

    public IReadOnlyList<CategoryGroupInfo> Groups { get; }

    public IReadOnlyList<CategoryInfo> Categories { get; }

    public IReadOnlyList<string> Relevant { get; }

    public CategoryInfo? Find(string category) => _categories.GetValueOrDefault(category);

    /// <summary>
    /// The broad kind of a category to compare places by. Null for the rest: a source calls much a business that another one
    /// knows better.
    /// </summary>
    public string? Kind(string? category) => category is not null && Find(category) is { Group: not Rest } known ? known.Group : null;

    /// <summary>Whether places of a category cover hectares, such as a park: its middle and its gate are far apart.</summary>
    public bool IsSpacious(string? category) => category is not null && _spacious.Contains(category);

    /// <summary>Whether businesses of a category come and go in rooms that stay, such as a shop.</summary>
    public bool IsTenant(string? category) => category is not null && _tenants.Contains(category);

    /// <summary>
    /// The category for what a source calls a place, from the general to the specific: the most specific name that is known.
    /// </summary>
    /// <returns>Null when none of them is known.</returns>
    public string? FromSource(string source, IEnumerable<string> names) =>
        _sources.TryGetValue(source, out var known) ? names.Reverse().Select(known.GetValueOrDefault).FirstOrDefault(c => c is not null) : null;

    /// <summary>The categories of a list of categories and groups, separated by commas.</summary>
    public string[] Expand(string list) =>
        [.. list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany(key => _categories.ContainsKey(key)
                ? [key]
                : _groups.GetValueOrDefault(key) ?? throw ProblemException.Invalid($"There is no category or group '{key}'."))
            .Distinct()];

    /// <summary>The categories that are called like one of the search keys: <c>museum</c>, <c>essen und trinken</c>.</summary>
    public string[] Named(IEnumerable<string> keys) => [.. keys.SelectMany(k => _named.GetValueOrDefault(k) ?? []).Distinct()];

    /// <summary><c>Theatre or opera</c> is asked for as a whole and by each of both.</summary>
    private static IEnumerable<string> Names(string en, string de) =>
        [en, .. en.Split(" or "), de, .. de.Split(" oder ")];

    private static T Load<T>(string name)
    {
        using var stream = typeof(Reference).Assembly.GetManifestResourceStream($"reference/{name}.json")!;
        return JsonSerializer.Deserialize<T>(stream, JsonSerializerOptions.Web)!;
    }

    private sealed record ReferenceFile(IReadOnlyList<CategoryGroupInfo> Groups, IReadOnlyList<CategoryEntry> Categories);

    private sealed record CategoryEntry(string Key, string Group, double Weight, string En, string De, string? Emoji, bool Spacious = false, bool Tenant = false);
}
