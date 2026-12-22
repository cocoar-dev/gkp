using System.Text.Json;
using Xunit;

namespace Gkp.Import.Tests;

public sealed class CommonsImagesTests
{
    private const string ByLicense = "https://creativecommons.org/licenses/by-sa/4.0";

    [Fact]
    public void A_picture_comes_with_its_author_and_its_license()
    {
        var image = Assert.Single(Parse(["Muster Palace.jpg"], Page("Muster Palace.jpg", new
        {
            Artist = """<a href="//commons.example/wiki/User:Erika" title="User:Erika">Erika&nbsp;Muster</a>""",
            AttributionRequired = "true",
            LicenseShortName = "CC BY-SA 4.0",
            LicenseUrl = ByLicense,
        }))).Image;
        Assert.Equal(new Image(
            "https://thumb.example/960px-Muster Palace.jpg", "https://commons.example/wiki/File:Muster Palace.jpg", "Erika Muster", "CC BY-SA 4.0", ByLicense,
            "https://thumb.example/330px-Muster Palace.jpg", 960, 640), image);
    }

    [Theory]
    [InlineData(3000, "https://thumb.example/330px-a.jpg", "https://thumb.example/960px-a.jpg", "https://thumb.example/960px-a.jpg", "https://thumb.example/330px-a.jpg", 960, 640)]
    [InlineData(600, "https://thumb.example/330px-a.jpg", "https://files.example/a.jpg", "https://files.example/a.jpg", "https://thumb.example/330px-a.jpg", 600, 400)]
    // Of a picture this small there is only the original. The service still says that it is 330 pixels wide.
    [InlineData(150, "https://files.example/a.jpg", null, "https://files.example/a.jpg", null, 150, 100)]
    [InlineData(3000, "https://thumb.example/page1-330px-a.jpg", "https://thumb.example/page1-960px-a.jpg", "https://thumb.example/page1-960px-a.jpg", "https://thumb.example/page1-330px-a.jpg", 960, 640)]
    [InlineData(3000, "https://thumb.example/a.jpg", null, "https://thumb.example/a.jpg", null, null, null)]
    public void The_size_is_that_of_the_version_taken(int original, string small, string? twice, string url, string? smallUrl, int? width, int? height)
    {
        var image = Assert.Single(Parse(["a.jpg"], Page("a.jpg", new { Artist = "Erika", LicenseShortName = "CC0" }, original, small, twice))).Image;
        Assert.Equal((url, smallUrl, width, height), (image.Url, image.SmallUrl, image.Width, image.Height));
    }

    [Fact]
    public void The_author_is_named_as_the_author_asks_for()
    {
        var image = Assert.Single(Parse(["a.jpg"], Page("a.jpg", new
        {
            Artist = "Erika",
            Attribution = "© <a href='//commons.example'>Erika Muster</a> / Muster Archive",
            AttributionRequired = "true",
            LicenseShortName = "CC BY 4.0",
        }))).Image;
        Assert.Equal(("© Erika Muster / Muster Archive", null), (image.Author, image.LicenseUrl));
    }

    [Fact]
    public void Without_a_license_or_the_author_it_asks_for_there_is_no_picture()
    {
        string[] files = ["free.jpg", "nobody.jpg", "unclear.jpg", "unlicensed.jpg", "talkative.jpg", "silent.jpg", "gone.jpg"];
        var images = Parse(files,
            Page("free.jpg", new { AttributionRequired = "false", LicenseShortName = "Public domain" }),
            Page("nobody.jpg", new { Artist = "<span></span>", AttributionRequired = "true", LicenseShortName = "CC BY 4.0" }),
            Page("unclear.jpg", new { LicenseShortName = "Attribution" }),
            Page("unlicensed.jpg", new { Artist = "Erika", AttributionRequired = "false" }),
            Page("talkative.jpg", new { Artist = new string('x', 301), AttributionRequired = "true", LicenseShortName = "CC BY 4.0" }),
            // An empty object of the service is a list.
            Page("silent.jpg", Array.Empty<string>()),
            new { title = "File:gone.jpg", missing = true });
        var (file, image) = Assert.Single(images);
        Assert.Equal(("free.jpg", null, "Public domain"), (file, image.Author, image.License));
    }

    [Fact]
    public void A_file_is_found_under_the_name_the_service_gives_it()
    {
        var said = new { Artist = "Erika", LicenseShortName = "CC0" };
        var json = JsonSerializer.Serialize(new
        {
            query = new
            {
                normalized = new[] { new { from = "File:muster_palace.jpg", to = "File:Muster palace.jpg" } },
                redirects = new[] { new { from = "File:Muster palace.jpg", to = "File:Palace of Muster.jpg" }, new { from = "File:Old.jpg", to = "File:New.jpg" } },
                pages = new[] { Page("New.jpg", said), Page("Palace of Muster.jpg", said) },
            },
        });
        Assert.Equal(
            [("muster_palace.jpg", "https://commons.example/wiki/File:Palace of Muster.jpg"), ("Old.jpg", "https://commons.example/wiki/File:New.jpg")],
            CommonsImages.Parse(json, ["muster_palace.jpg", "Old.jpg"]).Select(i => (i.File, i.Image.Page)));
    }

    [Theory]
    [InlineData("Unknown author<span style=\"display: none;\">Unknown author</span>", "Unknown author")]
    [InlineData("<b>Sculptor</b>: Erika<br><b>Image</b>: <a href=\"/x\">Max</a>", "Sculptor: Erika Image: Max")]
    [InlineData("<div class=\"fn value\">\nErika Muster</div>", "Erika Muster")]
    [InlineData("<style data-x=\"1\">.a > b { color: red }</style><p>Erika &amp; Max &lt;Muster&gt; \n</p>", "Erika & Max <Muster>")]
    [InlineData("<span> </span>", null)]
    public void Only_what_a_reader_sees_is_taken_from_the_page(string html, string? text) => Assert.Equal(text, CommonsImages.Plain(html));

    private static List<(string File, Image Image)> Parse(string[] files, params object[] pages) =>
        [.. CommonsImages.Parse(JsonSerializer.Serialize(new { query = new { pages } }), files)];

    private static object Page(string file, object said) => Page(file, said, 3000, $"https://thumb.example/330px-{file}", $"https://thumb.example/960px-{file}");

    private static object Page(string file, object said, int width, string small, string? twice) => new
    {
        title = $"File:{file}",
        imageinfo = new[]
        {
            new
            {
                thumburl = $"{small}?utm_source=commons",
                thumbwidth = 330,
                responsiveUrls = twice is null ? [] : new Dictionary<string, string> { ["2"] = $"{twice}?utm_source=commons" },
                url = $"https://files.example/{file}?utm_source=commons",
                width,
                height = width * 2 / 3,
                descriptionurl = $"https://commons.example/wiki/File:{file}",
                extmetadata = said is Array ? said : JsonSerializer.SerializeToElement(said).EnumerateObject().ToDictionary(p => p.Name, p => new { value = p.Value }),
            },
        },
    };
}
