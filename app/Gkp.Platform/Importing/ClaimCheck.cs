using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;

namespace Gkp.Platform.Importing;

/// <summary>A record as a tool delivered it.</summary>
internal sealed record DeliveredRecord(string ExternalId, JsonElement Claims, float? Confidence);

/// <param name="Record">Null when the record is unusable.</param>
/// <param name="Discarded">Attributes whose value was refused.</param>
/// <param name="UnknownCategory">What the source calls the place, when the catalog has no category for it.</param>
internal sealed record CheckedClaims(CheckedRecord? Record, IReadOnlyList<string> Discarded, string? UnknownCategory);

internal sealed record CheckedRecord(string ExternalId, string Claims, float? Confidence, byte[] Hash);

/// <summary>Holds imported values to the same rules as those a person enters.</summary>
public sealed class ClaimCheck(Attributes attributes, Reference reference)
{
    /// <summary>The names of the source for the kind of place, from the general to the specific.</summary>
    private const string SourceCategory = "source_category";

    /// <summary>The datasets behind the record, each with its license.</summary>
    private const string SourceDatasets = "source_datasets";

    /// <summary>What a source says beyond the attributes of a place, such as its identifier in another source.</summary>
    private const string SourcePrefix = "source_";

    private const int MaxExternalId = 200;
    private const int MaxList = 50;
    private const int MaxArticles = 1_000;

    /// <param name="supplements">The source only adds to places of others, so it need not know what kind of place it is.</param>
    internal CheckedClaims Check(string source, bool supplements, DeliveredRecord record)
    {
        var discarded = new List<string>();
        var claims = new SortedDictionary<string, JsonElement>(StringComparer.Ordinal);
        string? unknown = null;
        if (record.Claims.ValueKind == JsonValueKind.Object)
        {
            foreach (var claim in record.Claims.EnumerateObject().Where(c => c.Value.ValueKind != JsonValueKind.Null))
            {
                try
                {
                    claims[claim.Name] = claim.Name switch
                    {
                        SourceCategory => Names(claim.Value),
                        SourceDatasets => Datasets(claim.Value),
                        PlaceResolver.SourceArticles => Articles(claim.Value),
                        _ when claim.Name.StartsWith(SourcePrefix, StringComparison.Ordinal) => JsonSerializer.SerializeToElement(Text(claim.Name, claim.Value), CatalogEngine.Json),
                        _ => attributes.Check(claim.Name, claim.Value),
                    };
                }
                catch (ProblemException)
                {
                    discarded.Add(claim.Name);
                }
            }
        }

        if (claims.TryGetValue(SourceCategory, out var names))
        {
            var category = reference.FromSource(source, names.EnumerateArray().Select(n => n.GetString()!));
            unknown = category is null ? names.EnumerateArray().Last().GetString() : null;
            claims[Attributes.Category] = JsonSerializer.SerializeToElement(category ?? Reference.Unknown);
        }
        else if (!supplements && claims.TryAdd(Attributes.Category, JsonSerializer.SerializeToElement(Reference.Unknown)))
        {
            unknown = "";
        }

        if (!Attributes.Required.All(a => claims.ContainsKey(a) || (supplements && a == Attributes.Category)) || record.ExternalId.Length is 0 or > MaxExternalId)
        {
            return new(null, [], null);
        }

        var confidence = record.Confidence;
        if (confidence is not (null or (>= 0 and <= 1)))
        {
            confidence = null;
            discarded.Add("confidence");
        }

        var json = JsonSerializer.Serialize(claims, CatalogEngine.Json);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{json}|{confidence?.ToString("R", CultureInfo.InvariantCulture)}"));
        return new(new(record.ExternalId, json, confidence, hash), discarded, unknown);
    }

    private static JsonElement Names(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array && value.GetArrayLength() is >= 1 and <= MaxList
            ? JsonSerializer.SerializeToElement(value.EnumerateArray().Select(name => Text(SourceCategory, name)).ToArray(), CatalogEngine.Json)
            : throw ProblemException.Invalid($"'{SourceCategory}' must be a list of names.");

    private static JsonElement Datasets(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array && value.GetArrayLength() <= MaxList
            ? JsonSerializer.SerializeToElement(value.EnumerateArray().Select(d => d.ValueKind == JsonValueKind.Object
                ? new SourceDataset(
                    Text("dataset", d.TryGetProperty("dataset", out var name) ? name : default),
                    d.TryGetProperty("license", out var license) && license.ValueKind != JsonValueKind.Null ? Text("license", license) : null)
                : throw ProblemException.Invalid($"'{SourceDatasets}' must hold objects.")).ToArray(), CatalogEngine.Json)
            : throw ProblemException.Invalid($"'{SourceDatasets}' must be a list.");

    private static JsonElement Articles(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var articles) && articles is >= 0 and <= MaxArticles
            ? value
            : throw ProblemException.Invalid($"'{PlaceResolver.SourceArticles}' must be a whole number up to {MaxArticles}.");

    private static string Text(string what, JsonElement value)
    {
        try
        {
            return value.ValueKind == JsonValueKind.String
                ? Attributes.Text(what, value.GetString(), 200)
                : throw ProblemException.Invalid($"'{what}' must be a text.");
        }
        catch (InvalidOperationException)
        {
            throw ProblemException.Invalid($"'{what}' is no valid Unicode text.");
        }
    }

    private sealed record SourceDataset(string Dataset, string? License);
}
