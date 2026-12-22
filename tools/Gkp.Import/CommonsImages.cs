using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gkp.Import;

/// <summary>
/// The pictures of Wikimedia Commons that Wikidata names. Each has an author and a license of its own, and without them
/// nobody may show it.
/// </summary>
internal static partial class CommonsImages
{
    private const string Service = "https://commons.wikimedia.org/w/api.php";

    /// <summary>More the service does not take at once.</summary>
    private const int FilesPerQuestion = 50;

    /// <summary>
    /// Wide enough for a list. The service only has some widths ready, and with each it names the one for a screen with twice as
    /// many pixels: 960, or the original when that is not as wide.
    /// </summary>
    private const int SmallWidth = 330;

    private const int MaxAuthor = 300;

    /// <summary>Who does not say who asks may ask ten times a minute.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(6);

    /// <param name="files">The names of the files, such as <c>Example.jpg</c>.</param>
    /// <returns>The pictures by the name asked for. Those that nobody may show are missing.</returns>
    internal static async Task<IReadOnlyDictionary<string, Image>> DownloadAsync(HttpClient http, IReadOnlyCollection<string> files)
    {
        var blocks = files.Distinct().Order(StringComparer.Ordinal).Chunk(FilesPerQuestion).ToList();
        Console.WriteLine($"Asking Wikimedia Commons for {files.Count} pictures, which takes about {(blocks.Count * Pause).TotalMinutes:F0} min ...");
        var images = new Dictionary<string, Image>();
        foreach (var (index, block) in blocks.Index())
        {
            await Task.Delay(index == 0 ? TimeSpan.Zero : Pause);
            var answer = await Web.AskAsync(http, Service, new()
            {
                ["action"] = "query",
                ["format"] = "json",
                ["formatversion"] = "2",
                ["redirects"] = "1",
                ["prop"] = "imageinfo",
                ["iiprop"] = "url|size|extmetadata",
                ["iiurlwidth"] = $"{SmallWidth}",
                ["iiextmetadatafilter"] = "Artist|Attribution|AttributionRequired|LicenseShortName|LicenseUrl",
                ["titles"] = string.Join('|', block.Select(Title)),
            });
            foreach (var (file, image) in Parse(answer, block))
            {
                images[file] = image;
            }
        }

        return images;
    }

    internal static IEnumerable<(string File, Image Image)> Parse(string json, IEnumerable<string> files)
    {
        using var answer = JsonDocument.Parse(json);
        var query = answer.RootElement.GetProperty("query");
        // The service writes some names in another way, and some files have moved.
        Dictionary<string, string> Renamed(string how) => query.TryGetProperty(how, out var names)
            ? names.EnumerateArray().ToDictionary(n => n.GetProperty("from").GetString()!, n => n.GetProperty("to").GetString()!)
            : [];
        var (written, moved) = (Renamed("normalized"), Renamed("redirects"));
        var images = query.GetProperty("pages").EnumerateArray().ToDictionary(page => page.GetProperty("title").GetString()!, Read);
        foreach (var file in files)
        {
            var title = written.GetValueOrDefault(Title(file), Title(file));
            if (images.GetValueOrDefault(moved.GetValueOrDefault(title, title)) is { } image)
            {
                yield return (file, image);
            }
        }
    }

    private static string Title(string file) => $"File:{file}";

    private static Image? Read(JsonElement page)
    {
        if (!page.TryGetProperty("imageinfo", out var versions) || !versions[0].TryGetProperty("thumburl", out var address)
            || !versions[0].TryGetProperty("extmetadata", out var said) || said.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var file = versions[0];
        var small = Address(address);
        var url = file.TryGetProperty("responsiveUrls", out var larger) && larger.TryGetProperty("2", out var twice) ? Address(twice) : small;
        var (width, height) = Size(url, Address(file.GetProperty("url")), file.GetProperty("width").GetInt32(), file.GetProperty("height").GetInt32());

        string? Said(string what) => said.TryGetProperty(what, out var part) ? Plain(part.GetProperty("value").ToString()) : null;
        // Some authors say how they want to be named.
        var author = Said("Attribution") ?? Said("Artist");
        return Said("LicenseShortName") is { } license && (author is null ? Said("AttributionRequired") == "false" : author.Length <= MaxAuthor)
            ? new Image(url, file.GetProperty("descriptionurl").GetString()!, author, license, Said("LicenseUrl"), small == url ? null : small, width, height)
            : null;
    }

    /// <summary>What follows an address only tells the service who sent the reader.</summary>
    private static string Address(JsonElement address) => address.GetString()!.Split('?')[0];

    /// <summary>The service says how large the original is. The name of another version starts with its width.</summary>
    private static (int? Width, int? Height) Size(string url, string original, int width, int height) =>
        url == original ? (width, height)
        : WidthInName().Match(url) is { Success: true } name && int.Parse(name.Groups[1].Value) is var scaled ? (scaled, (int)Math.Round((double)height * scaled / width))
        : (null, null);

    /// <summary>The text of a piece of HTML, without what a reader would not see either.</summary>
    internal static string? Plain(string html)
    {
        var text = WebUtility.HtmlDecode(Tag().Replace(Break().Replace(Hidden().Replace(html, ""), " "), ""));
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length > 0 ? text : null;
    }

    [GeneratedRegex(@"<(\w+)[^>]*display:\s*none[^>]*>.*?</\1>|<style\b.*?</style>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Hidden();

    [GeneratedRegex(@"<(br|/?(p|div|li|tr|td|dt|dd))\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex Break();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"\b(\d{1,5})px-[^/]*$")]
    private static partial Regex WidthInName();
}
