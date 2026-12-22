using System.Text.Json.Serialization;

namespace Gkp.Import;

/// <summary>What a source says about a place, in the attributes of the catalog. What it does not say is left out.</summary>
internal sealed record Claims
{
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("aliases")]
    public IReadOnlyList<string>? Aliases { get; init; }

    /// <summary>The categories of the source from general to specific. The platform derives its own category.</summary>
    [JsonPropertyName("source_category")]
    public IReadOnlyList<string>? SourceCategory { get; init; }

    [JsonPropertyName("position")]
    public required Position Position { get; init; }

    [JsonPropertyName("address")]
    public Address? Address { get; init; }

    [JsonPropertyName("website")]
    public string? Website { get; init; }

    [JsonPropertyName("email")]
    public string? Email { get; init; }

    [JsonPropertyName("phone")]
    public string? Phone { get; init; }

    [JsonPropertyName("operating_status")]
    public string? OperatingStatus { get; init; }

    [JsonPropertyName("opening_hours")]
    public Schedule? OpeningHours { get; init; }

    [JsonPropertyName("short_description")]
    public ShortDescription? ShortDescription { get; init; }

    [JsonPropertyName("image")]
    public Image? Image { get; init; }

    /// <summary>The item of Wikidata and the article of Wikipedia about the place, as the source writes them.</summary>
    [JsonPropertyName("source_wikidata")]
    public string? SourceWikidata { get; init; }

    [JsonPropertyName("source_wikipedia")]
    public string? SourceWikipedia { get; init; }

    /// <summary>The number of languages in which Wikipedia has an article about the place.</summary>
    [JsonPropertyName("source_articles")]
    public int? SourceArticles { get; init; }

    /// <summary>The datasets behind the record, each with its license.</summary>
    [JsonPropertyName("source_datasets")]
    public required IReadOnlyList<SourceDataset> SourceDatasets { get; init; }
}

internal readonly record struct Position(
    [property: JsonPropertyName("lat")] double Lat,
    [property: JsonPropertyName("lon")] double Lon);

internal sealed record Address(
    [property: JsonPropertyName("street")] string? Street,
    [property: JsonPropertyName("postcode")] string? Postcode,
    [property: JsonPropertyName("locality")] string? Locality,
    [property: JsonPropertyName("region")] string? Region,
    [property: JsonPropertyName("country")] string? Country);

/// <summary>What a place is, in a few words.</summary>
internal sealed record ShortDescription(
    [property: JsonPropertyName("de")] string? De,
    [property: JsonPropertyName("en")] string? En);

/// <summary>A picture with what its license asks for. The author is only missing when the license does not ask for one.</summary>
/// <param name="SmallUrl">A version of it for lists.</param>
/// <param name="Width">Of the picture at <paramref name="Url"/>, in pixels, as the height.</param>
internal sealed record Image(
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("page")] string Page,
    [property: JsonPropertyName("author")] string? Author,
    [property: JsonPropertyName("license")] string License,
    [property: JsonPropertyName("licenseUrl")] string? LicenseUrl,
    [property: JsonPropertyName("smallUrl")] string? SmallUrl = null,
    [property: JsonPropertyName("width")] int? Width = null,
    [property: JsonPropertyName("height")] int? Height = null);

internal sealed record SourceDataset(
    [property: JsonPropertyName("dataset")] string Dataset,
    [property: JsonPropertyName("license")] string? License);

internal sealed record SourceRecord(string ExternalId, Claims Claims, double? Confidence);
