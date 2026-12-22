using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Gkp.Import.Tests;

public sealed class WikidataTests
{
    [Fact]
    public void Everything_an_item_says_becomes_a_claim()
    {
        var item = Item("Q1", new { articles = 42, at = "Point(10.5 50.5)", websites = 1, website = "https://example.org/" },
            ("name", "de", "Schloss Muster"), ("name", "en", "Muster Palace"), ("short", "de", "Schloss in Musterstadt"), ("short", "en", "palace in Musterstadt"),
            ("alias", "en", "The Palace"), ("alias", "de", "Musterburg"), ("alias", "en", "Musterburg"));

        var record = Assert.Single(Read("de", item));
        Assert.Equal("Q1", record.ExternalId);
        var claims = record.Claims;
        Assert.Equal("Schloss Muster", claims.Name);
        Assert.Equal(["Muster Palace", "Musterburg", "The Palace"], claims.Aliases);
        Assert.Equal(new Position(50.5, 10.5), claims.Position);
        Assert.Equal(new ShortDescription("Schloss in Musterstadt", "palace in Musterstadt"), claims.ShortDescription);
        Assert.Equal(("https://example.org/", 42), (claims.Website, claims.SourceArticles));
        Assert.Null(claims.SourceCategory);
        Assert.Equal([new("Wikidata", "CC0-1.0")], claims.SourceDatasets);
        // The name is the one used on site.
        Assert.Equal("Muster Palace", Assert.Single(Read("en", item)).Claims.Name);
    }

    [Theory]
    [InlineData("Point(1.3E-4 51.5)", 51.5, 0.00013)]
    [InlineData("Point(-4.0E-5 -2.5E-4)", -0.00025, -0.00004)]
    public void Next_to_the_prime_meridian_a_position_is_written_with_an_exponent(string at, double lat, double lon) =>
        Assert.Equal(new Position(lat, lon), Assert.Single(Read("en", Item("Q1", new { articles = 1, websites = 0, at }, ("name", "en", "Place")))).Claims.Position);

    [Fact]
    public void Only_what_stands_somewhere_is_a_place()
    {
        var source = Source("de",
            Item("Q1", new { articles = 9, websites = 0 }, ("name", "de", "Eine Person")),
            Item("Q2", new { articles = 9, websites = 0, at = "Point(10.5 50.5)", when = "1471-04-14T00:00:00Z" }, ("name", "de", "Eine Schlacht")),
            Item("Q3", new { articles = 9, websites = 0, at = "Point(10.5 50.5)" }, ("short", "de", "ohne Namen")),
            Item("Q4", new { articles = 9, websites = 0, at = "<http://www.wikidata.org/entity/Q405> Point(10.5 50.5)" }, ("name", "de", "Ein Krater")),
            Item("Q5", new { articles = 0, websites = 2, website = "https://example.org/a", at = "Point(-10.5 -50.5)" }, ("name", "en", "Place")));

        var claims = Assert.Single(source.Read()).Claims;
        Assert.Equal(("Place", new Position(-50.5, -10.5), 0), (claims.Name, claims.Position, claims.SourceArticles));
        // Of several websites nothing says which one is meant.
        Assert.Null(claims.Website);
        Assert.Null(claims.Aliases);
        Assert.Null(claims.ShortDescription);
        Assert.Equal(["7 items asked for, 2 of them do not exist any more", "2 skipped without a position, 1 events, 1 without a name", "0 pictures left out, because nobody knows their license or author"], source.Report());
    }

    [Fact]
    public void An_item_keeps_its_picture_only_when_it_may_be_shown()
    {
        object Facts(string image) => new { articles = 1, websites = 0, at = "Point(10.5 50.5)", image = $"http://commons.example/wiki/Special:FilePath/{image}" };
        var (facts, texts) = Answers([Item("Q1", Facts("Muster%20Palace%20%28a%29.jpg"), ("name", "de", "Schloss")), Item("Q2", Facts("b.jpg"), ("name", "de", "Turm"))]);
        var items = WikidataItems.Parse(facts, texts).ToList();
        Assert.Equal(["Muster Palace (a).jpg", "b.jpg"], items.Select(i => i.File));

        var image = new Image("https://thumb.example/a.jpg", "https://commons.example/a", "Erika Muster", "CC BY 4.0", null);
        var source = new WikidataItems([items[0] with { Image = image }, items[1]], 2, "2026-01-31", "de");
        Assert.Equal([image, null], source.Read().Select(r => r.Claims.Image));
        Assert.Contains("1 pictures left out, because nobody knows their license or author", source.Report());
    }

    [Fact]
    public async Task An_answer_that_breaks_off_is_asked_for_again()
    {
        const string Whole = """{ "results": { "bindings": [] } }""";
        using var service = new Service((HttpStatusCode.OK, Whole[..20]), (HttpStatusCode.TooManyRequests, "Slow down"), (HttpStatusCode.OK, Whole));
        using var http = new HttpClient(service);
        Assert.Equal(Whole, await WikidataItems.AskAsync(http, "{ $items }", ["Q1", "Q2"]));
        Assert.Equal("query={ wd:Q1 wd:Q2 }", WebUtility.UrlDecode(service.Question));
        Assert.Equal(3, service.Asked);

        using var broken = new Service((HttpStatusCode.OK, Whole[..20]));
        using var other = new HttpClient(broken);
        await Assert.ThrowsAsync<HttpRequestException>(() => WikidataItems.AskAsync(other, "$items", ["Q1"]));
        Assert.Equal(4, broken.Asked);

        // What is wrong with the question stays wrong.
        using var strict = new Service((HttpStatusCode.BadRequest, ""));
        using var last = new HttpClient(strict);
        await Assert.ThrowsAsync<HttpRequestException>(() => WikidataItems.AskAsync(last, "$items", ["Q1"]));
        Assert.Equal(1, strict.Asked);
    }

    /// <summary>Gives one answer after the other, and the last one from then on.</summary>
    private sealed class Service(params (HttpStatusCode Status, string Text)[] answers) : HttpMessageHandler
    {
        public int Asked { get; private set; }

        public string Question { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Question = await request.Content!.ReadAsStringAsync(cancellationToken);
            var (status, text) = answers[Math.Min(Asked++, answers.Length - 1)];
            return new(status) { Content = new StringContent(text), Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero) } };
        }
    }

    private static IReadOnlyList<SourceRecord> Read(string language, params (string Facts, string Texts)[] items) => [.. Source(language, items).Read()];

    private static WikidataItems Source(string language, params (string Facts, string Texts)[] items)
    {
        var (facts, texts) = Answers(items);
        return new([.. WikidataItems.Parse(facts, texts)], items.Length + 2, "2026-01-31", language);
    }

    private static (string Facts, string Texts) Answers((string Facts, string Texts)[] items)
    {
        string Answer(IEnumerable<string> rows) => $$"""{ "results": { "bindings": [{{string.Join(',', rows.Where(r => r.Length > 0))}}] } }""";
        return (Answer(items.Select(i => i.Facts)), Answer(items.Select(i => i.Texts)));
    }

    /// <summary>One item as the service answers both questions about it.</summary>
    private static (string Facts, string Texts) Item(string id, object facts, params (string Kind, string Language, string Text)[] texts)
    {
        var item = new { value = $"http://www.wikidata.org/entity/{id}" };
        var cells = JsonSerializer.SerializeToElement(facts).EnumerateObject().ToDictionary(f => f.Name, f => (object)new { value = f.Value.ToString() });
        cells["item"] = item;
        return (JsonSerializer.Serialize(cells), string.Join(',', texts.Select(t => JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["item"] = item,
            ["kind"] = new { value = t.Kind },
            ["text"] = new Dictionary<string, string> { ["value"] = t.Text, ["xml:lang"] = t.Language },
        }))));
    }
}
