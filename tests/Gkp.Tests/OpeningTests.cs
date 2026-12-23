using System.Net;
using System.Text.Json;
using Gkp.Platform.Api;

namespace Gkp.Tests;

/// <summary>Whether a place is open at a moment. The rule itself is tested in Rust.</summary>
public sealed class OpeningTests(Platform platform) : PlatformTests(platform)
{
    private static readonly string[] Week = ["mo", "tu", "we", "th", "fr", "sa", "su"];

    public override ValueTask DisposeAsync()
    {
        Platform.Host.Clock.Ahead = TimeSpan.Zero;
        return base.DisposeAsync();
    }

    private static object Daily(string from, string until) =>
        Entry("opening_hours", new { weekly = new[] { new { days = Week, intervals = new[] { new { from, until } } } } });

    private Task<SearchAnswer> Search(string query) => Get<SearchAnswer>($"places?{query}", Reader);

    private static (string, string)[] States(SearchAnswer answer) => [.. answer.Items.Select(p => (p.Name, p.Opening!.Status)).Order()];

    /// <summary>Four pubs next to each other, somewhere in the time zone of Vienna.</summary>
    private async Task<string> Pubs(double lat)
    {
        await Create("Abendwirt", "pub", lat, 15, Daily("17:00", "02:00"));
        await Create("Mittagswirt", "pub", lat, 15.0001, Daily("11:00", "15:00"));
        await Create("Schweigewirt", "pub", lat, 15.0002);
        await Create("Umbauwirt", "pub", lat, 15.0003, Daily("17:00", "02:00"), Entry("operating_status", "temporarily_closed"));
        await Create("Altwirt", "pub", lat, 15.0004, Entry("operating_status", "permanently_closed"));
        return FormattableString.Invariant($"lat={lat}&lon=15&radius=100");
    }

    [Fact]
    public async Task A_search_says_what_is_open()
    {
        var here = await Pubs(47.1);
        Assert.All((await Search(here)).Items, p => Assert.Null(p.Opening));

        var all = await Search($"{here}&at=2026-07-14T18:00");
        Assert.Equal([("Abendwirt", "open"), ("Mittagswirt", "closed"), ("Schweigewirt", "unknown"), ("Umbauwirt", "unknown")], States(all));
        var opening = all.Items.ToDictionary(p => p.Name, p => p.Opening);
        Assert.Equal(new("2026-07-14T18:00", "open", "2026-07-15T02:00"), opening["Abendwirt"]);
        Assert.Equal(new("2026-07-14T18:00", "closed", "2026-07-15T11:00"), opening["Mittagswirt"]);

        Assert.Equal([("Abendwirt", "open")], States(await Search($"{here}&at=2026-07-14T18:00&opening=open")));
        Assert.Equal([("Abendwirt", "open")], States(await Search($"{here}&at=2026-07-15T01:30&opening=open&q=pub")));
        Assert.Equal([("Mittagswirt", "closed")], States(await Search($"{here}&at=2026-07-14T18:00&opening=closed")));
        Assert.Equal([("Altwirt", "closed"), ("Mittagswirt", "closed")], States(await Search($"{here}&at=2026-07-14T18:00&opening=closed&includeClosed=true")));
        Assert.Equal([("Schweigewirt", "unknown"), ("Umbauwirt", "unknown")], States(await Search($"{here}&at=2026-07-14T18:00&opening=unknown")));
        Assert.Equal(3, (await Search($"{here}&at=2026-07-14T18:00&opening=open,%20unknown")).Items.Count);
        // Nobody knows the hours on a holiday.
        Assert.Empty((await Search($"{here}&at=2026-12-25T18:00&opening=open")).Items);
    }

    [Fact]
    public async Task Now_is_the_time_at_each_place()
    {
        await Create("Zeitlokal Wien", "pub", 48.2, 16.37, Daily("09:00", "17:00"));
        await Create("Zeitlokal London", "pub", 51.5, -0.12, Daily("09:00", "17:00"));
        // After the clocks went forward in both cities.
        var now = new DateTimeOffset(DateTimeOffset.UtcNow.Year + 1, 7, 14, 15, 30, 20, TimeSpan.Zero);
        Platform.Host.Clock.Ahead = now - DateTimeOffset.UtcNow;
        var year = now.Year;
        var opening = (await Search("q=zeitlokal&at=now")).Items.ToDictionary(p => p.Name, p => p.Opening);
        Assert.Equal(new($"{year}-07-14T17:30", "closed", $"{year}-07-15T09:00"), opening["Zeitlokal Wien"]);
        Assert.Equal(new($"{year}-07-14T16:30", "open", $"{year}-07-14T17:00"), opening["Zeitlokal London"]);
        Assert.Equal(["Zeitlokal London"], (await Search("q=zeitlokal&opening=open")).Items.Select(p => p.Name));
        Assert.Equal(2, (await Search($"q=zeitlokal&at={year}-07-14T16:30&opening=open")).Items.Count);
    }

    /// <summary>The nearest and the best known places have no hours, and more of them than the search looks at.</summary>
    [Fact]
    public async Task A_filter_fills_the_limit()
    {
        const int Silent = 400, Closed = 20, Open = 12;
        object Claims(int i) => new
        {
            name = $"Ort {i}",
            category = "museum",
            position = At(46.9 + (i * 0.00001), 15.5),
            address = new { street = $"Musterweg {i}" },
            website = "https://example.org/",
            opening_hours = i < Silent ? (JsonElement?)null : JsonSerializer.SerializeToElement(new
            {
                weekly = new[] { new { days = Week, intervals = new[] { i < Silent + Closed ? new { from = "08:00", until = "09:00" } : new { from = "10:00", until = "18:00" } } } },
            }),
        };
        await Platform.Import("overture", "crowd", [15, 46, 16, 47],
            [.. Enumerable.Range(0, Silent + Closed + Open).Select(i => ($"crowd-{i}", Guid.CreateVersion7(), Claims(i)))]);
        const string Here = "lat=46.9&lon=15.5&radius=1000&at=2026-07-14T12:00";
        foreach (var question in new[] { Here, $"{Here}&q=museum" })
        {
            var ten = await Search($"{question}&opening=open&limit=10");
            Assert.Equal((10, true), (ten.Items.Count, ten.Truncated));
            Assert.All(ten.Items, p => Assert.Equal("open", p.Opening!.Status));
            var all = await Search($"{question}&opening=open");
            Assert.Equal((Open, false), (all.Items.Count, all.Truncated));
            // Not all of the places without hours were looked at.
            Assert.True((await Search($"{question}&opening=open,unknown&limit=200")).Truncated);
        }
    }

    [Fact]
    public async Task The_hours_say_whether_a_place_is_open()
    {
        var place = await Create("Nachtwirt", "pub", 48.21, 16.31, Daily("20:00", "04:00"));
        Assert.Null((await Get<HoursAnswer>($"places/{place.Id}/hours")).Opening);
        var hours = await Get<HoursAnswer>($"places/{place.Id}/hours?from=2026-07-01&until=2026-07-02&at=2026-07-14T03:00");
        Assert.Equal((new("2026-07-14T03:00", "open", "2026-07-14T04:00"), 2), (hours.Opening, hours.Days.Count));
        Assert.Equal(new("2026-12-23T05:00", "closed", "2026-12-23T20:00"), (await Get<HoursAnswer>($"places/{place.Id}/hours?at=2026-12-23T05:00")).Opening);
        // Nobody knows its hours on Christmas Eve.
        Assert.Equal(new("2026-12-24T05:00", "unknown", null), (await Get<HoursAnswer>($"places/{place.Id}/hours?at=2026-12-24T05:00")).Opening);
        foreach (var edge in new[] { "0001-01-01T00:00", "9999-12-31T23:59" })
        {
            Assert.Equal(edge, (await Get<HoursAnswer>($"places/{place.Id}/hours?at={edge}")).Opening!.At);
        }
    }

    [Fact]
    public async Task The_description_of_the_API_has_the_moment()
    {
        var parameters = (await Get<JsonElement>("openapi.json")).GetProperty("paths").GetProperty("/api/v1/places").GetProperty("get").GetProperty("parameters")
            .EnumerateArray().ToDictionary(p => p.GetProperty("name").GetString()!);
        Assert.Contains("2026-12-26T18:00", parameters["at"].GetProperty("description").GetString());
        Assert.Contains("separated by commas", parameters["opening"].GetProperty("description").GetString());
    }

    [Theory]
    [InlineData("places?q=x&at=18:00")]
    [InlineData("places?q=x&at=2026-12-26T18:00Z")]
    [InlineData("places?q=x&at=2026-02-30T18:00")]
    [InlineData("places?q=x&opening=opened")]
    [InlineData("places?q=x&opening=open,")]
    [InlineData("places?opening=open")]
    [InlineData("places/0197c2a4-5d1e-7c3a-9b60-2f4e8d1a7c55/hours?at=tomorrow")]
    public async Task Refuses_what_it_cannot_read(string path) => await Fails(await Reader.GetAsync($"/api/v1/{path}"), HttpStatusCode.BadRequest, "invalid");
}
