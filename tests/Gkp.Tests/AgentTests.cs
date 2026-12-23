using System.Text.Json;
using Gkp.Platform.Api;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Gkp.Tests;

/// <summary>What the tools for agents answer.</summary>
public sealed class AgentTests(Platform platform) : DeliveryTests(platform)
{
    private static readonly string[] Tools = ["get_coverage", "get_opening_hours", "get_place", "list_categories", "search_places"];

    private async Task<CallToolResult> Call(string tool, object arguments)
    {
        using var client = Platform.Host.User("read");
        await using var agent = await Platform.Host.Agent(client);
        return await agent.CallToolAsync(tool, JsonSerializer.SerializeToElement(arguments).EnumerateObject().ToDictionary(a => a.Name, a => (object?)a.Value));
    }

    private async Task<JsonElement> Ask(string tool, object arguments)
    {
        using var client = Platform.Host.User("read");
        await using var agent = await Platform.Host.Agent(client);
        var result = await Call(tool, arguments);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.True(result.IsError != true, text);
        var answer = result.StructuredContent!.Value;
        Assert.True(JsonElement.DeepEquals(answer, JsonElement.Parse(text)));
        var schema = (await agent.ListToolsAsync()).Single(t => t.Name == tool).ProtocolTool.OutputSchema!.Value;
        Fits(answer, schema, schema, tool);
        return answer;
    }

    /// <summary>Clients refuse an answer that does not fit the schema of its tool.</summary>
    private static void Fits(JsonElement value, JsonElement schema, JsonElement root, string path)
    {
        // A type that occurs twice is described once: `#/properties/a/items`.
        if (schema.TryGetProperty("$ref", out var reference))
        {
            schema = reference.GetString()!.Split('/').Skip(1).Aggregate(root, (at, name) => at.GetProperty(name));
        }

        if (value.ValueKind == JsonValueKind.Array)
        {
            Assert.All(value.EnumerateArray(), item => Fits(item, schema.GetProperty("items"), root, path + "[]"));
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var required in schema.TryGetProperty("required", out var names) ? names.EnumerateArray().Select(n => n.GetString()!) : [])
        {
            Assert.True(value.TryGetProperty(required, out _), $"{path} has no {required}.");
        }

        foreach (var property in value.EnumerateObject())
        {
            Assert.True(schema.GetProperty("properties").TryGetProperty(property.Name, out var known), $"{path}.{property.Name} is not in the schema.");
            Fits(property.Value, known, root, $"{path}.{property.Name}");
        }
    }

    private static string[] Texts(JsonElement answer, string list) => [.. answer.GetProperty(list).EnumerateArray().Select(t => t.GetString()!)];

    private static string[] Names(JsonElement answer, string list) => [.. answer.GetProperty(list).EnumerateArray().Select(t => t.GetProperty("name").GetString()!)];

    private static object Hours(params string[] days) => Entry("opening_hours", new { weekly = new[] { new { days, intervals = new[] { new { from = "10:00", until = "18:00" } } } } });

    [Theory]
    [InlineData("2026-07-28")]
    [InlineData("2025-11-25")]
    public async Task Describes_its_tools(string version)
    {
        using var client = Platform.Host.User("read");
        await using var agent = await Platform.Host.Agent(client, version);
        Assert.Contains("search_places", agent.ServerInstructions);
        var tools = await agent.ListToolsAsync();
        Assert.Equal(Tools, tools.Select(t => t.Name).Order());
        Assert.All(tools, tool =>
        {
            Assert.NotEmpty(tool.Description);
            Assert.True(tool.ProtocolTool.Annotations!.ReadOnlyHint);
            Assert.NotNull(tool.ProtocolTool.OutputSchema);
            Assert.All(tool.JsonSchema.TryGetProperty("properties", out var arguments) ? arguments.EnumerateObject() : [], a => Assert.True(a.Value.TryGetProperty("description", out _)));
        });
        Assert.Equal(["id"], tools.Single(t => t.Name == "get_place").JsonSchema.GetProperty("required").EnumerateArray().Select(r => r.GetString()));
    }

    [Fact]
    public async Task Finds_places_and_names_their_sources()
    {
        var region = NewRegion();
        var (lat, lon) = (region.Lat + 0.05, region.Lon + 0.05);
        await Import(region, [new($"{region.Name}-osm", new
        {
            name = "Uhrenmuseum", position = region.Point(300), source_category = new[] { "tourism", "tourism=museum" }, address = new { street = "Musterweg 1", locality = "Musterstadt" },
        }, null)], source: "osm");
        var entered = await Create("Uhrenmuseum Depot", "museum", lat, lon, Entry("short_description", new { de = "Lager für Uhren", en = "store of clocks" }));

        var answer = await Ask("search_places", new { q = "uhrenmuseum", lat, lon, radius = 1000 });
        Assert.Equal(("covered", false, 0), (answer.GetProperty("coverage").GetString(), answer.GetProperty("truncated").GetBoolean(), Texts(answer, "notes").Length));
        var hits = answer.GetProperty("places").EnumerateArray().ToDictionary(p => p.GetProperty("name").GetString()!);
        Assert.Equal(["Uhrenmuseum", "Uhrenmuseum Depot"], hits.Keys.Order());
        var hit = hits["Uhrenmuseum Depot"];
        Assert.Equal(["id", "name", "category", "position", "distanceMetres", "shortDescription"], hit.EnumerateObject().Select(p => p.Name));
        Assert.Equal((entered.Id, "museum", 0), (hit.GetProperty("id").GetGuid(), hit.GetProperty("category").GetString(), hit.GetProperty("distanceMetres").GetDouble()));
        Assert.Equal("store of clocks", hit.GetProperty("shortDescription").GetProperty("en").GetString());
        Assert.Equal("Musterweg 1", hits["Uhrenmuseum"].GetProperty("address").GetProperty("street").GetString());
        Assert.InRange(hits["Uhrenmuseum"].GetProperty("distanceMetres").GetDouble(), 290, 310);
        Assert.Equal(["Editorial", "OpenStreetMap"], Names(answer, "sources"));
        Assert.Equal("© OpenStreetMap contributors", answer.GetProperty("sources")[1].GetProperty("attribution").GetString());

        answer = await Ask("search_places", new { category = "museum", lat, lon, radius = 1000, limit = 1 });
        Assert.True(answer.GetProperty("truncated").GetBoolean());
        Assert.Contains("More places match", Assert.Single(Texts(answer, "notes")));
    }

    [Fact]
    public async Task An_empty_search_never_says_that_there_is_nothing()
    {
        var region = NewRegion();
        await Import(region, [new($"{region.Name}-1", Claims(region, "Uhrenmuseum"))]);
        var (lat, lon) = (region.Lat + 0.05, region.Lon + 0.05);
        foreach (var (question, coverage, note) in new (object, string, string)[]
        {
            (new { q = "zoo", lat, lon, radius = 1000 }, "covered", "can still exist"),
            (new { q = "zoo", lat, lon, radius = 50_000 }, "partly", "only a part of this area"),
            (new { lat = -60, lon = -150, radius = 1000 }, "none", "No source was imported"),
            (new { q = "xylophonwerkstatt" }, "unknown", "does not mean that the place does not exist"),
        })
        {
            var answer = await Ask("search_places", question);
            Assert.Equal((0, coverage), (answer.GetProperty("places").GetArrayLength(), answer.GetProperty("coverage").GetString()));
            Assert.Contains(note, Assert.Single(Texts(answer, "notes")));
        }
    }

    [Fact]
    public async Task Says_when_a_position_is_doubtful_or_a_place_closed()
    {
        var region = NewRegion();
        Delivered Museum(string id, string street, double north) => new($"{region.Name}-{id}", new
        {
            name = $"Haus {street}",
            position = region.Point(north),
            source_category = new[] { "arts_and_entertainment", "museum" },
            website = "https://example.org/",
            address = new { street, postcode = "1020", locality = "Musterstadt", country = "AT" },
        }, 0.9f);
        await Import(region, [.. Enumerable.Range(1, 5).Select(i => Museum($"{i}", $"Beispielweg {i}", 60 * i)), Museum("far", "Beispielweg 9", 1250)]);
        var far = (await PlaceOf($"{region.Name}-far"))!.Value;
        var answer = await Ask("search_places", new { q = "haus beispielweg 9", lat = region.Lat + 0.05, lon = region.Lon + 0.05, radius = 3000 });
        var hits = answer.GetProperty("places").EnumerateArray().ToList();
        Assert.True(hits.Single(h => h.GetProperty("id").GetGuid() == far).GetProperty("positionDoubtful").GetBoolean());
        Assert.Contains(Texts(answer, "notes"), n => n.Contains("Do not use the position"));
        Assert.Contains(Texts(await Ask("get_place", new { id = far }), "notes"), n => n.Contains("Do not use the position"));

        await Create("Altes Kino Beispiel", "cinema", region.Lat - 1, region.Lon, Entry("operating_status", "permanently_closed"));
        Assert.Empty((await Ask("search_places", new { q = "altes kino beispiel" })).GetProperty("places").EnumerateArray());
        var closed = Assert.Single((await Ask("search_places", new { q = "altes kino beispiel", includeClosed = true })).GetProperty("places").EnumerateArray());
        Assert.Equal("permanently_closed", closed.GetProperty("closed").GetString());
    }

    [Fact]
    public async Task Tells_what_is_known_about_a_place_and_what_is_not()
    {
        var place = await Create("Glasmuseum", "museum", 60, 10,
            Entry("website", "https://museum.example/"), Entry("short_description", new { de = "Museum für Glas" }), Hours("mo"),
            Entry("image", new
            {
                url = "https://upload.wikimedia.org/a.jpg",
                page = "https://commons.wikimedia.org/wiki/File:A.jpg",
                author = "Erika Muster",
                license = "CC BY 4.0",
            }));
        var answer = await Ask("get_place", new { id = place.Id });
        Assert.Equal(("Glasmuseum", "https://museum.example/", true), (answer.GetProperty("name").GetString(), answer.GetProperty("website").GetString(), answer.GetProperty("openingHoursKnown").GetBoolean()));
        Assert.Equal(new LocalizedText("Museum für Glas", null), answer.GetProperty("shortDescription").Deserialize<LocalizedText>(Json));
        Assert.Equal(("Erika Muster", "CC BY 4.0"), (answer.GetProperty("image").GetProperty("author").GetString(), answer.GetProperty("image").GetProperty("license").GetString()));
        Assert.Equal(["aliases", "features", "address", "email", "phone", "description", "operating_status", "visit_minutes"], Texts(answer, "unknown"));
        Assert.Equal("unknown", answer.GetProperty("operatingStatus").GetString());
        Assert.Contains("not known to be closed", Assert.Single(Texts(answer, "notes")));
        Assert.DoesNotContain("Test Editor", answer.GetRawText());
    }

    [Fact]
    public async Task Tells_what_became_of_a_place()
    {
        var (one, two) = (await Create("Doppelhaus", lat: 61, lon: 11), await Create("Doppelhaus Museum", lat: 61, lon: 11));
        two = await Merge(one, two.Id);
        var answer = await Ask("get_place", new { id = one.Id });
        Assert.Equal(two.Id, answer.GetProperty("id").GetGuid());
        Assert.Contains($"Use the id {two.Id}", Texts(answer, "notes")[0]);

        await Place(await Try(two.Id, "withdraw", new { expectedRevision = two.Revision }));
        Assert.Contains("Do not recommend it", Texts(await Ask("get_place", new { id = two.Id }), "notes")[0]);
    }

    [Fact]
    public async Task Never_takes_unknown_hours_for_closed()
    {
        var place = await Create("Turmmuseum", "museum", 48.21, 16.38, Hours("mo", "tu"));
        var answer = await Ask("get_opening_hours", new { id = place.Id, from = "2026-07-13", until = "2026-07-15" });
        Assert.Equal((true, "Europe/Vienna"), (answer.GetProperty("known").GetBoolean(), answer.GetProperty("timeZone").GetString()));
        var days = answer.GetProperty("days").EnumerateArray().ToList();
        Assert.Equal(("2026-07-13", "monday", "open"), (days[0].GetProperty("date").GetString(), days[0].GetProperty("weekday").GetString(), days[0].GetProperty("status").GetString()));
        Assert.Equal(("10:00", "18:00"), (days[0].GetProperty("hours")[0].GetProperty("from").GetString(), days[0].GetProperty("hours")[0].GetProperty("until").GetString()));
        Assert.Equal(("Editorial", 3), (answer.GetProperty("source").GetProperty("name").GetString(), days.Count));

        var christmas = await Ask("get_opening_hours", new { id = place.Id, from = "2026-12-25", until = "2026-12-25" });
        Assert.Contains("nobody knows the hours", Assert.Single(Texts(christmas, "notes")));

        await Edit(place, Entry("operating_status", "temporarily_closed"));
        Assert.Contains("closed for a time", Assert.Single(Texts(await Ask("get_opening_hours", new { id = place.Id }), "notes")));

        var unknown = await Ask("get_opening_hours", new { id = (await Create("Torhaus", lat: 48.22, lon: 16.39)).Id });
        Assert.Equal((false, 7), (unknown.GetProperty("known").GetBoolean(), unknown.GetProperty("days").GetArrayLength()));
        Assert.All(unknown.GetProperty("days").EnumerateArray(), d => Assert.Equal("unknown", d.GetProperty("status").GetString()));
        Assert.Contains("does not mean that the place is closed", Assert.Single(Texts(unknown, "notes")));
    }

    [Fact]
    public async Task Tells_in_one_search_what_is_open()
    {
        var known = await Create("Abendmuseum Eins", "museum", 63, 13, Hours("mo"));
        await Create("Abendmuseum Zwei", "museum", 63.001, 13);
        // A Monday. Nobody has listed the holidays in Norway.
        var answer = await Ask("search_places", new { q = "abendmuseum", at = "2026-07-13T12:00", opening = "open" });
        var hit = Assert.Single(answer.GetProperty("places").EnumerateArray());
        Assert.Equal(known.Id, hit.GetProperty("id").GetGuid());
        Assert.Equal(new Opening("2026-07-13T12:00", "open", "2026-07-13T18:00"), hit.GetProperty("opening").Deserialize<Opening>(Json));
        Assert.Contains(Texts(answer, "notes"), n => n.Contains("opening hours are not known are not in this answer"));
        Assert.Contains(Texts(answer, "notes"), n => n.Contains("public holidays there are not known"));

        answer = await Ask("search_places", new { q = "abendmuseum", at = "2026-07-13T12:00", opening = "open,unknown" });
        Assert.Equal(["open", "unknown"], answer.GetProperty("places").EnumerateArray().Select(p => p.GetProperty("opening").GetProperty("status").GetString()!).Order());
        Assert.DoesNotContain(Texts(answer, "notes"), n => n.Contains("are not in this answer"));

        answer = await Ask("search_places", new { q = "abendmuseum", at = "2026-07-13T20:00", opening = "open" });
        Assert.Empty(answer.GetProperty("places").EnumerateArray());
        Assert.Contains(Texts(answer, "notes"), n => n.Contains("Search without 'opening'"));
    }

    [Fact]
    public async Task Tells_whether_a_place_is_open_at_a_moment()
    {
        var place = await Create("Mittagsmuseum", "museum", 48.24, 16.33, Hours("mo", "tu"));
        var answer = await Ask("get_opening_hours", new { id = place.Id, from = "2026-07-13", until = "2026-07-13", at = "2026-07-13T19:00" });
        Assert.Equal(new Opening("2026-07-13T19:00", "closed", "2026-07-14T10:00"), answer.GetProperty("opening").Deserialize<Opening>(Json));
        Assert.Empty(Texts(answer, "notes"));
        // The day is known, the moment is not.
        answer = await Ask("get_opening_hours", new { id = place.Id, from = "2026-07-13", until = "2026-07-13", at = "2026-07-15T12:00" });
        Assert.Contains("nobody knows the hours", Assert.Single(Texts(answer, "notes")));
        Assert.False((await Ask("get_opening_hours", new { id = place.Id })).TryGetProperty("opening", out _));
    }

    [Fact]
    public async Task Says_when_the_sources_contradict_each_other()
    {
        var id = Guid.CreateVersion7();
        object Claims(string from) => new
        {
            name = "Streitmuseum",
            position = At(48.23, 16.3),
            category = "museum",
            opening_hours = new { weekly = new[] { new { days = new[] { "mo" }, intervals = new[] { new { from, until = "18:00" } } } } },
        };
        await Platform.Import("osm", "contradiction", Vienna, ("contradiction", id, Claims("09:00")));
        await Edit((await Get(id)).Place!, Hours("mo"));
        await Platform.Import("osm", "contradiction", Vienna, ("contradiction", id, Claims("08:00")));
        Assert.Equal(["opening_hours"], Texts(await Ask("get_place", new { id }), "contradictory"));
        Assert.Contains("contradict each other", Texts(await Ask("get_opening_hours", new { id, from = "2026-07-13", until = "2026-07-13" }), "notes")[0]);
        var search = await Ask("search_places", new { q = "streitmuseum", at = "2026-07-13T12:00" });
        Assert.Contains("contradict each other about the hours of: Streitmuseum", Assert.Single(Texts(search, "notes")));
    }

    [Fact]
    public async Task Lists_the_categories_that_the_search_accepts()
    {
        var answer = await Ask("list_categories", new { });
        var reference = await Get<ReferenceAnswer>("reference");
        var groups = answer.GetProperty("groups").EnumerateArray().ToList();
        Assert.Equal(reference.Groups.Select(g => g.Key), groups.Select(g => g.GetProperty("key").GetString()!));
        string[] categories = [.. groups.SelectMany(g => g.GetProperty("categories").EnumerateArray()).Select(c => c.GetProperty("key").GetString()!)];
        Assert.Equal(reference.Categories.Select(c => c.Key).Order(), categories.Order());
        string[] features = [.. answer.GetProperty("features").EnumerateArray().Select(f => f.GetProperty("key").GetString()!)];
        await Ask("search_places", new { q = "a", category = string.Join(',', groups.Select(g => g.GetProperty("key").GetString()).Concat(categories)), feature = string.Join(',', features) });
    }

    [Fact]
    public async Task Says_what_the_catalog_covers_and_how_old_it_is()
    {
        var region = NewRegion();
        await Import(region, [new($"{region.Name}-1", Claims(region, "Uhrenmuseum"))]);
        var answer = await Ask("get_coverage", new { });
        var known = answer.GetProperty("regions").EnumerateArray().Single(r => r.GetProperty("region").GetString() == region.Name);
        Assert.Equal(("Overture Maps Places", 0, 1), (known.GetProperty("source").GetString(), known.GetProperty("ageDays").GetInt32(), known.GetProperty("records").GetInt32()));
        Assert.Equal(region.Lat, known.GetProperty("bounds").GetProperty("south").GetDouble(), 6);
        Assert.Contains("OpenStreetMap", Names(answer, "sources"));
    }

    [Theory]
    [InlineData("search_places", "{}", "needs a text in 'q' or an area")]
    [InlineData("search_places", """{"q":"a","category":"musem"}""", "no category or group 'musem'")]
    [InlineData("search_places", """{"lat":48.2}""", "both 'lat' and 'lon'")]
    [InlineData("search_places", """{"query":"museum"}""", "has no argument 'query'. There are: q, category")]
    [InlineData("search_places", """{"q":"a","lat":"north","lon":16}""", "'lat' must be of the type number")]
    [InlineData("search_places", """{"q":"a","limit":0}""", "'limit' must be at least 1")]
    [InlineData("search_places", """{"q":"a","at":"18:00"}""", "'at' must be 'now' or a local date and time")]
    [InlineData("search_places", """{"q":"a","opening":"opened"}""", "one or more of open, closed and unknown")]
    [InlineData("get_place", "{}", "needs the argument 'id'")]
    [InlineData("get_place", """{"id":"Uhrenmuseum"}""", "search_places finds it by the name")]
    [InlineData("get_place", """{"id":"0197c2a4-5d1e-7c3a-9b60-2f4e8d1a7c55"}""", "There is no place 0197c2a4")]
    [InlineData("get_opening_hours", """{"id":"0197c2a4-5d1e-7c3a-9b60-2f4e8d1a7c55"}""", "There is no place 0197c2a4")]
    [InlineData("get_opening_hours", """{"id":"0197c2a4-5d1e-7c3a-9b60-2f4e8d1a7c55","from":"tomorrow"}""", "'from' must be a date such as")]
    [InlineData("list_categories", """{"q":"a"}""", "It takes none")]
    public async Task An_error_says_what_to_do_better(string tool, string arguments, string reason)
    {
        var result = await Call(tool, JsonElement.Parse(arguments));
        Assert.True(result.IsError);
        Assert.Contains(reason, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }
}
