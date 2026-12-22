using System.Collections.Frozen;
using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;

namespace Gkp.Platform.Catalog;

/// <summary>The categories and features of the catalog, from <c>database/reference</c>.</summary>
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
    private readonly FrozenDictionary<string, string[]> _groups;
    private readonly FrozenDictionary<string, string[]> _named;
    private readonly FrozenDictionary<string, string[]> _namedFeatures;
    private readonly Dictionary<string, Dictionary<string, string>> _sources;

    public Reference(CatalogEngine engine)
    {
        var file = Load<ReferenceFile>("categories");
        _sources = Load<Dictionary<string, Dictionary<string, string>>>("source-categories");
        Groups = [.. file.Groups.Select(g => new CategoryGroupInfo(g.Key, g.En, g.De, g.Emoji, g.Color))];
        Features = [.. file.Features.Select(f => new FeatureInfo(f.Key, f.En, f.De))];
        var emoji = file.Groups.ToDictionary(g => g.Key, g => g.Emoji);
        Categories = [.. file.Categories.Select(c => new CategoryInfo(c.Key, c.Group, c.Weight, c.En, c.De, c.Emoji ?? emoji[c.Group]))];
        _categories = Categories.ToFrozenDictionary(c => c.Key);
        _groups = Categories.GroupBy(c => c.Group).ToFrozenDictionary(g => g.Key, g => g.Select(c => c.Key).ToArray());
        _spacious = file.Categories.Where(c => c.Spacious).Select(c => c.Key).ToFrozenSet();
        Tenants = file.Categories.Where(c => c.Tenant).Select(c => c.Key).ToFrozenSet();
        Areas = [.. file.Categories.Where(c => c.Area).Select(c => c.Key)];
        Relevant = [.. Categories.Where(c => c.Weight >= RelevantForTravel).Select(c => c.Key).Except(Areas)];

        _named = ByKey(engine, file.Categories.SelectMany(c => Names(c.En, c.De, c.Also).Select(name => (name, new[] { c.Key })))
            .Concat(file.Groups.SelectMany(g => Names(g.En, g.De, g.Also).Select(name => (name, _groups[g.Key])))));
        _namedFeatures = ByKey(engine, file.Features.SelectMany(f => Names(f.En, f.De, f.Also).Select(name => (name, new[] { f.Key }))));
    }

    public IReadOnlyList<CategoryGroupInfo> Groups { get; }

    public IReadOnlyList<CategoryInfo> Categories { get; }

    /// <summary>What a place can be besides its category. It can have several of them.</summary>
    public IReadOnlyList<FeatureInfo> Features { get; }

    /// <summary>Without a text or a category, only places of these are shown.</summary>
    public IReadOnlyList<string> Relevant { get; }

    /// <summary>
    /// The categories of places that have others in them, such as a district. People look around them, however little known
    /// they are, and only whoever asks for them gets to see them.
    /// </summary>
    public IReadOnlyList<string> Areas { get; }

    /// <returns>Null without a category.</returns>
    public bool? IsArea(string? category) => category is null ? null : Areas.Contains(category);

    public CategoryInfo? Find(string category) => _categories.GetValueOrDefault(category);

    /// <summary>
    /// The broad kind of a category to compare places by. Null for the rest: a source calls much a business that another one
    /// knows better.
    /// </summary>
    public string? Kind(string? category) => category is not null && Find(category) is { Group: not Rest } known ? known.Group : null;

    /// <summary>Whether places of a category cover hectares, such as a park: its middle and its gate are far apart.</summary>
    public bool IsSpacious(string? category) => category is not null && _spacious.Contains(category);

    /// <summary>Categories whose businesses come and go in rooms that stay, such as a shop.</summary>
    public FrozenSet<string> Tenants { get; }

    public bool IsTenant(string? category) => category is not null && Tenants.Contains(category);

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

    /// <summary>The features of a list, separated by commas.</summary>
    public string[] ExpandFeatures(string list) =>
        [.. list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(key => Features.Any(f => f.Key == key) ? key : throw ProblemException.Invalid($"There is no feature '{key}'."))
            .Distinct()];

    /// <summary>The categories that are called like one of the search keys: <c>museum</c>, <c>essen und trinken</c>.</summary>
    public string[] Named(IEnumerable<string> keys) => Named(_named, keys);

    /// <summary>The features that are called like one of the search keys: <c>speakeasy</c>, <c>versteckte bar</c>.</summary>
    public string[] NamedFeatures(IEnumerable<string> keys) => Named(_namedFeatures, keys);

    private static string[] Named(FrozenDictionary<string, string[]> names, IEnumerable<string> keys) =>
        [.. keys.SelectMany(k => names.GetValueOrDefault(k) ?? []).Distinct()];

    /// <summary>What is meant by the search keys of each name.</summary>
    private static FrozenDictionary<string, string[]> ByKey(CatalogEngine engine, IEnumerable<(string Name, string[] Meant)> names) =>
        names.SelectMany(n => engine.Keys(n.Name).Select(key => (Key: key, n.Meant)))
            .GroupBy(n => n.Key)
            .ToFrozenDictionary(n => n.Key, n => n.SelectMany(x => x.Meant).Distinct().ToArray());

    /// <summary><c>Theatre or opera</c> is asked for as a whole and by each of both.</summary>
    /// <param name="also">Other words people search it by, such as the plural.</param>
    private static IEnumerable<string> Names(string en, string de, IReadOnlyList<string>? also) =>
        [en, .. en.Split(" or "), de, .. de.Split(" oder "), .. also ?? []];

    private static T Load<T>(string name)
    {
        using var stream = typeof(Reference).Assembly.GetManifestResourceStream($"reference/{name}.json")!;
        return JsonSerializer.Deserialize<T>(stream, JsonSerializerOptions.Web)!;
    }

    private sealed record ReferenceFile(
        IReadOnlyList<GroupEntry> Groups, IReadOnlyList<CategoryEntry> Categories, IReadOnlyList<FeatureEntry> Features);

    private sealed record GroupEntry(string Key, string En, string De, string Emoji, string Color, IReadOnlyList<string>? Also);

    private sealed record CategoryEntry(
        string Key, string Group, double Weight, string En, string De, string? Emoji, IReadOnlyList<string>? Also,
        bool Spacious = false, bool Tenant = false, bool Area = false);

    private sealed record FeatureEntry(string Key, string En, string De, IReadOnlyList<string>? Also);
}
