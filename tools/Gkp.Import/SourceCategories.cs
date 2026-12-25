using System.Text.Json;

namespace Gkp.Import;

/// <summary>What the catalog makes of the kinds of places a source names. The service reads the same file.</summary>
internal static class SourceCategories
{
    /// <summary>Companies and services that nobody visits on the way. A person can still enter one.</summary>
    internal const string LeftOut = "business";

    /// <summary>The kinds of a source with the category of the catalog.</summary>
    internal static Dictionary<string, string> Of(string source)
    {
        using var file = typeof(SourceCategories).Assembly.GetManifestResourceStream("source-categories.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(file)![source];
    }
}
