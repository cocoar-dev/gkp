using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gkp.Import;

/// <summary>
/// What Wikidata knows about the places of a region: how well known they are, what they are in a few words and what else
/// they are called. OpenStreetMap says which items to ask for, so nothing is read that no place has.
/// </summary>
internal sealed partial class WikidataItems : ISource
{
    private const string Service = "https://query.wikidata.org/sparql";

    /// <summary>The service answers so many within some seconds, and gives up after 60.</summary>
    private const int ItemsPerQuestion = 400;

    private const int MaxAliases = 10;

    private static readonly IReadOnlyList<SourceDataset> Datasets = [new("Wikidata", "CC0-1.0")];

    private readonly IReadOnlyList<Item> _items;

    private readonly int _asked;

    private readonly string _language;

    private int _placeless;

    private int _events;

    private int _nameless;

    /// <param name="language">The one spoken in the region.</param>
    internal WikidataItems(IReadOnlyList<Item> items, int asked, string release, string language)
    {
        (_items, _asked, _language) = (items, asked, language);
        Release = release;
    }

    public string Key => Arguments.Wikidata;

    /// <summary>The day it was read: the items change all the time, and nobody numbers their versions.</summary>
    public string Release { get; }

    internal static async Task<WikidataItems> DownloadAsync(Arguments arguments)
    {
        string[] ids;
        using (var extract = await OsmExtract.DownloadAsync(arguments))
        {
            // Some places name several items, and then nothing says which one is meant.
            ids = [.. extract.Read().Select(r => r.Claims.SourceWikidata).OfType<string>().Where(id => ItemId().IsMatch(id))
                .Distinct().Order(StringComparer.Ordinal)];
        }

        Console.WriteLine($"Asking Wikidata for {ids.Length} items ...");
        using var http = Web.Client();
        var items = new List<Item>();
        foreach (var block in ids.Chunk(ItemsPerQuestion))
        {
            items.AddRange(Parse(await AskAsync(http, Facts, block), await AskAsync(http, Texts, block)));
        }

        var language = Region.Known.GetValueOrDefault(arguments.Region)?.Country is "AT" or "DE" ? "de" : "en";
        return new WikidataItems(items, ids.Length, DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), language);
    }

    public IEnumerable<SourceRecord> Read()
    {
        _placeless = _events = _nameless = 0;
        foreach (var item in _items)
        {
            // Without a position the item is a person, a company or a chain, and a point in time makes it an event.
            // OpenStreetMap often names them for the tomb, the shop or the memorial.
            if (item.Position is not { } position)
            {
                _placeless++;
            }
            else if (item.IsEvent)
            {
                _events++;
            }
            else if ((_language == "de" ? item.NameDe ?? item.NameEn : item.NameEn ?? item.NameDe) is not { } name)
            {
                _nameless++;
            }
            else
            {
                var aliases = new[] { item.NameDe, item.NameEn }.Concat(item.Aliases).OfType<string>()
                    .Where(alias => alias != name).Distinct().Take(MaxAliases).ToArray();
                yield return new SourceRecord(item.Id, new Claims
                {
                    Name = name,
                    Aliases = aliases.Length > 0 ? aliases : null,
                    Position = position,
                    Website = item.Website,
                    ShortDescription = item.ShortDe is null && item.ShortEn is null ? null : new(item.ShortDe, item.ShortEn),
                    SourceArticles = item.Articles,
                    SourceDatasets = Datasets,
                }, null);
            }
        }
    }

    public void Dispose()
    {
        // Everything is in memory.
    }

    public IEnumerable<string> Report()
    {
        yield return $"{_asked} items asked for, {_asked - _items.Count} of them do not exist any more";
        yield return $"{_placeless} skipped without a position, {_events} events, {_nameless} without a name";
    }

    /// <summary>The answers of the service to both questions, in the format application/sparql-results+json.</summary>
    internal static IEnumerable<Item> Parse(string facts, string texts)
    {
        var said = Rows(texts).ToLookup(row => row["item"].Text, row => (Kind: row["kind"].Text, row["text"].Language, row["text"].Text));
        foreach (var row in Rows(facts))
        {
            string? One(string kind, string language) =>
                said[row["item"].Text].Where(t => t.Kind == kind && t.Language == language).Select(t => t.Text).FirstOrDefault();
            yield return new Item(
                row["item"].Text.Split('/')[^1],
                row.TryGetValue("at", out var at) ? Point(at.Text) : null,
                row.ContainsKey("when"),
                int.Parse(row["articles"].Text, CultureInfo.InvariantCulture),
                One("name", "de"), One("name", "en"), One("short", "de"), One("short", "en"),
                // An item can have several, such as that of an exhibition, and nothing says which one is that of the place.
                row["websites"].Text == "1" ? row["website"].Text : null,
                [.. said[row["item"].Text].Where(t => t.Kind == "alias").Select(t => t.Text).Distinct().Order(StringComparer.Ordinal)]);
        }
    }

    private static List<Dictionary<string, (string Text, string? Language)>> Rows(string json)
    {
        using var answer = JsonDocument.Parse(json);
        return [.. answer.RootElement.GetProperty("results").GetProperty("bindings").EnumerateArray().Select(row => row.EnumerateObject()
            .ToDictionary(cell => cell.Name, cell => (
                cell.Value.GetProperty("value").GetString()!.Trim(),
                cell.Value.TryGetProperty("xml:lang", out var language) ? language.GetString() : null)))];
    }

    // Two questions, because the service takes minutes for both in one. The smallest of several values and not any of
    // them: otherwise the same item would say something else each time.
    private const string Facts = """
        SELECT ?item (COUNT(DISTINCT ?article) AS ?articles) (MIN(STR(?point)) AS ?at) (MIN(?time) AS ?when)
          (COUNT(DISTINCT ?site) AS ?websites) (MIN(STR(?site)) AS ?website) WHERE {
          VALUES ?item { $items }
          ?item wikibase:sitelinks [].
          OPTIONAL { ?item wdt:P625 ?point }
          OPTIONAL { ?item wdt:P585 ?time }
          OPTIONAL { ?item wdt:P856 ?site }
          OPTIONAL { ?article schema:about ?item; schema:isPartOf/wikibase:wikiGroup "wikipedia" }
        } GROUP BY ?item
        """;

    private const string Texts = """
        SELECT ?item ?kind ?text WHERE {
          VALUES ?item { $items }
          { ?item rdfs:label ?text BIND("name" AS ?kind) }
          UNION { ?item schema:description ?text BIND("short" AS ?kind) }
          UNION { ?item skos:altLabel ?text BIND("alias" AS ?kind) }
          FILTER(LANG(?text) IN ("de", "en"))
        }
        """;

    /// <summary>One question at a time, and as patient as the service asks for.</summary>
    internal static async Task<string> AskAsync(HttpClient http, string question, IEnumerable<string> ids)
    {
        question = question.Replace("$items", string.Join(' ', ids.Select(id => $"wd:{id}")), StringComparison.Ordinal);
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Service)
            {
                Content = new FormUrlEncodedContent([new("query", question)]),
                Headers = { { "Accept", "application/sparql-results+json" } },
            };
            using var answer = await http.SendAsync(request);
            var text = answer.IsSuccessStatusCode ? await answer.Content.ReadAsStringAsync() : null;
            if (text is not null && IsComplete(text))
            {
                return text;
            }

            if (attempt == 4 || answer.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError))
            {
                throw new HttpRequestException(
                    text is null ? $"Wikidata answered with {(int)answer.StatusCode}." : "Wikidata broke off its answer several times.");
            }

            await Task.Delay(answer.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(10 * attempt));
        }
    }

    /// <summary>Out of time the service stops in the middle of an answer that began as a success.</summary>
    private static bool IsComplete(string json)
    {
        try
        {
            using var _ = JsonDocument.Parse(json);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary><c>Point(16.37 48.2)</c>, with the longitude first. Another globe stands before it.</summary>
    private static Position? Point(string text) =>
        WellKnownText().Match(text) is { Success: true } match
            ? new Position(
                Math.Round(double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture), 7),
                Math.Round(double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), 7))
            : null;

    [GeneratedRegex(@"^Q\d+$")]
    private static partial Regex ItemId();

    [GeneratedRegex(@"^Point\((-?[\d.]+) (-?[\d.]+)\)$", RegexOptions.IgnoreCase)]
    private static partial Regex WellKnownText();

    /// <param name="Articles">The number of languages in which Wikipedia has an article.</param>
    internal sealed record Item(
        string Id, Position? Position, bool IsEvent, int Articles, string? NameDe, string? NameEn, string? ShortDe, string? ShortEn, string? Website,
        IReadOnlyList<string> Aliases);
}
