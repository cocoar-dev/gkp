using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;

namespace Gkp.Tests;

public sealed class ReportTests(Platform platform) : PlatformTests(platform)
{
    /// <summary>Somebody who may report and has not done so yet.</summary>
    private HttpClient Somebody() => Platform.Host.WithToken(PlatformHost.Token(["suggest"], user: Guid.NewGuid().ToString("N")));

    private static Task<HttpResponseMessage> TryReport(HttpClient client, Guid place, object report) =>
        client.PostAsJsonAsync($"/api/v1/places/{place}/reports", report);

    private static async Task<ReportInfo> Report(HttpClient client, Guid place, string topic = "closed", string? text = null)
    {
        var response = await TryReport(client, place, new { topic, text });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await Read<ReportInfo>(response);
    }

    private Task<HttpResponseMessage> TryDecide(long report, string status, string? note = null) =>
        Editor.PostAsJsonAsync($"/api/v1/reports/{report}/decide", new { status, note });

    private async Task<ReportInfo> Decide(long report, string status, string? note = null)
    {
        var response = await TryDecide(report, status, note);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Read<ReportInfo>(response);
    }

    private Task<HttpResponseMessage> TrySettle(PlaceProfile place, long report, string phone = "+43 1 5550100") =>
        Editor.PutAsJsonAsync($"/api/v1/places/{place.Id}/entries", new { expectedRevision = place.Revision, entries = new[] { Entry("phone", phone) }, report });

    private async Task<ReportInfo> Current(ReportInfo report) =>
        Assert.Single((await Get<ReportList>($"reports?place={report.Place.Id}")).Items, r => r.Id == report.Id);

    [Fact]
    public async Task Whoever_reports_learns_what_became_of_it()
    {
        using var somebody = Somebody();
        var place = await Create("Lantern Museum");
        var report = await Report(somebody, place.Id, "opening_hours", "  Closed on Monday.\nThe sign says so.  ");
        Assert.Equal((place.Id, "Lantern Museum", ReportTopic.OpeningHours, "Closed on Monday.\nThe sign says so.", "Test Editor", ReportStatus.Open, false),
            (report.Place.Id, report.Place.Name, report.Topic, report.Text, report.ReportedBy, report.Status, report.PlaceChanged));
        Assert.Empty(report.Decisions);
        Assert.InRange(report.ReportedAt, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));

        var declined = await Decide(report.Id, "declined", "The sign is an old one.");
        var decision = Assert.Single(declined.Decisions);
        Assert.Equal((ReportStatus.Declined, ReportStatus.Declined, "The sign is an old one.", "Test Editor", null),
            (declined.Status, decision.Status, decision.Note, decision.By, decision.Revision));

        // Whoever reported it gets the answer, but not who gave it.
        var own = Assert.Single((await Get<ReportList>("reports", somebody)).Items);
        decision = Assert.Single(own.Decisions);
        Assert.Equal((ReportStatus.Declined, "The sign is an old one.", null, null), (own.Status, decision.Note, decision.By, decision.Revision));
        // Neither the place nor its history knows of it.
        Assert.Equal(place.Revision, (await Get(place.Id)).Place!.Revision);
    }

    [Fact]
    public async Task What_is_missing_is_left_out()
    {
        using var somebody = Somebody();
        var place = await Create("Sparse");
        var answer = await (await TryReport(somebody, place.Id, new { topic = "closed", text = " \n " })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(
            ["id", "place", "topic", "reportedBy", "reportedAt", "placeChanged", "status", "decisions"], answer.EnumerateObject().Select(p => p.Name));
        Assert.Equal(HttpStatusCode.OK, (await TryDecide(answer.GetProperty("id").GetInt64(), "done")).StatusCode);
        var decision = (await Get<JsonElement>("reports", somebody)).GetProperty("items")[0].GetProperty("decisions")[0];
        Assert.Equal(["status", "at"], decision.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task Others_do_not_see_a_report()
    {
        using var one = Somebody();
        using var other = Somebody();
        var place = await Create("Discreet");
        var first = await Report(one, place.Id);
        var second = await Report(other, place.Id, "position");
        await Decide((await Report(other, place.Id, "position")).Id, "done");

        var seen = await Get<ReportList>($"reports?place={place.Id}", one);
        Assert.Equal((1, first.Id), (seen.Open, Assert.Single(seen.Items).Id));
        // The filters do not change what is open.
        seen = await Get<ReportList>("reports?status=done", other);
        Assert.Equal((1, ReportStatus.Done), (seen.Open, Assert.Single(seen.Items).Status));
        Assert.Equal([second.Id, first.Id], (await Get<ReportList>($"reports?place={place.Id}&status=open")).Items.Select(r => r.Id));

        await Fails(await TryReport(Reader, place.Id, new { topic = "closed" }), HttpStatusCode.Forbidden, "forbidden");
        await Fails(await Reader.GetAsync("/api/v1/reports"), HttpStatusCode.Forbidden, "forbidden");
        await Fails(await one.PostAsJsonAsync($"/api/v1/reports/{first.Id}/decide", new { status = "done" }), HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task Lists_the_newest_first()
    {
        using var somebody = Somebody();
        var place = await Create("Busy");
        var reports = new List<long>();
        foreach (var topic in new[] { "closed", "opening_hours", "position" })
        {
            reports.Add((await Report(somebody, place.Id, topic)).Id);
        }

        await Decide(reports[0], "done");
        await Decide(reports[1], "declined");
        async Task<IEnumerable<long>> Ids(string question) => (await Get<ReportList>($"reports?{question}", somebody)).Items.Select(r => r.Id);
        Assert.Equal([reports[2], reports[1], reports[0]], await Ids(""));
        Assert.Equal([reports[2], reports[1]], await Ids("limit=2"));
        Assert.Equal([reports[1], reports[0]], await Ids("status=done,declined"));
        Assert.Equal([reports[2]], await Ids("status=open"));
        Assert.Empty(await Ids($"place={Guid.NewGuid()}"));
    }

    [Fact]
    public async Task A_report_follows_its_place()
    {
        using var somebody = Somebody();
        // The older place stays, and the merge does not change what is known about it.
        var target = await Create("Twin Gallery");
        var place = await Create("Twin Gallery");
        var before = await Report(somebody, place.Id);
        var merged = await Merge(place, target.Id);
        Assert.Equal(target.Id, merged.Id);
        var after = await Report(somebody, place.Id);
        Assert.Equal((target.Id, false), (after.Place.Id, after.PlaceChanged));

        var found = (await Get<ReportList>($"reports?place={target.Id}")).Items;
        Assert.Equal([(after.Id, target.Id, false), (before.Id, target.Id, true)], found.Select(r => (r.Id, r.Place.Id, r.PlaceChanged)));

        // The place that stayed settles what was reported about the other one.
        var settled = await TrySettle(merged, before.Id);
        Assert.Equal(HttpStatusCode.OK, settled.StatusCode);
        Assert.Equal(ReportStatus.Done, (await Current(before)).Status);
    }

    [Fact]
    public async Task Says_that_the_place_changed_since()
    {
        using var somebody = Somebody();
        var place = await Create("Changing");
        var report = await Report(somebody, place.Id);
        Assert.False((await Current(report)).PlaceChanged);
        await Edit(place, Entry("phone", "+43 1 5550100"));
        Assert.True((await Current(report)).PlaceChanged);
        Assert.False((await Report(somebody, place.Id)).PlaceChanged);
    }

    [Fact]
    public async Task A_change_of_the_place_settles_a_report()
    {
        using var somebody = Somebody();
        var (place, other) = (await Create("Settled"), await Create("Another"));
        var (report, foreign) = (await Report(somebody, place.Id), await Report(somebody, other.Id));

        // Nothing happens when one of both cannot.
        await Fails(await TrySettle(place with { Revision = place.Revision - 1 }, report.Id), HttpStatusCode.Conflict, "revision_changed");
        await Fails(await TrySettle(place, foreign.Id), HttpStatusCode.Conflict, "conflict");
        await Fails(await TrySettle(place, 999_999_999), HttpStatusCode.Conflict, "conflict");
        Assert.Equal((place.Revision, null), ((await Get(place.Id)).Place!.Revision, (await Get(place.Id)).Place!.Phone));
        var open = await Current(report);
        Assert.Equal((ReportStatus.Open, 0), (open.Status, open.Decisions.Count));
        Assert.Equal(ReportStatus.Open, (await Current(foreign)).Status);

        var changed = await Place(await TrySettle(place, report.Id));
        Assert.Equal("+43 1 5550100", changed.Phone);
        var settled = await Current(report);
        var decision = Assert.Single(settled.Decisions);
        Assert.Equal((ReportStatus.Done, ReportStatus.Done, changed.Revision, "Test Editor"), (settled.Status, decision.Status, decision.Revision, decision.By));
        Assert.Null(Assert.Single((await Get<ReportList>($"reports?place={place.Id}", somebody)).Items.Single().Decisions).Revision);

        // Settled already, whether the revision is the right one or not.
        await Fails(await TrySettle(changed, report.Id, "+43 1 5550101"), HttpStatusCode.Conflict, "conflict");
        await Fails(await TrySettle(place, report.Id, "+43 1 5550101"), HttpStatusCode.Conflict, "conflict");
        Assert.Equal("+43 1 5550100", (await Get(place.Id)).Place!.Phone);
    }

    [Fact]
    public async Task A_decided_report_can_be_opened_again()
    {
        using var somebody = Somebody();
        var place = await Create("Reopened");
        var report = await Report(somebody, place.Id);
        await Fails(await TryDecide(report.Id, "open"), HttpStatusCode.Conflict, "conflict");
        await Decide(report.Id, "done");
        await Fails(await TryDecide(report.Id, "done"), HttpStatusCode.Conflict, "conflict");
        await Fails(await TryDecide(report.Id, "declined"), HttpStatusCode.Conflict, "conflict");
        await Decide(report.Id, "open", "It is still closed.");
        await Decide(report.Id, "declined");
        var decided = await Decide(report.Id, "open");
        Assert.Equal(ReportStatus.Open, decided.Status);
        Assert.Equal([ReportStatus.Done, ReportStatus.Open, ReportStatus.Declined, ReportStatus.Open], decided.Decisions.Select(d => d.Status));
        Assert.Equal([null, "It is still closed.", null, null], decided.Decisions.Select(d => d.Note));
    }

    [Fact]
    public async Task Only_the_first_of_several_decisions_counts()
    {
        using var somebody = Somebody();
        for (var round = 0; round < 5; round++)
        {
            var place = await Create($"Decided {round}");
            var report = await Report(somebody, place.Id);
            var answers = await Task.WhenAll(
                TryDecide(report.Id, "done"), TryDecide(report.Id, "declined"), TryDecide(report.Id, "done"), TrySettle(place, report.Id));
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict, HttpStatusCode.Conflict, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
            Assert.Single((await Current(report)).Decisions);
            Assert.Equal(answers[3].IsSuccessStatusCode, (await Get(place.Id)).Place!.Phone is not null);
        }
    }

    [Fact]
    public async Task Refuses_what_makes_no_sense()
    {
        using var somebody = Somebody();
        var place = await Create("Strict");
        foreach (var body in new object[]
        {
            new { topic = "other" }, new { topic = "other", text = " \n " }, new { topic = "closed", text = new string('x', 1001) },
            new { topic = "closed", text = "a\0b" }, new { topic = "smell", text = "Bad" }, new { topic = 0 }, new { text = "No topic" },
            new { topic = "closed", status = "done" },
        })
        {
            await Fails(await TryReport(somebody, place.Id, body), HttpStatusCode.BadRequest, "invalid");
        }

        foreach (var question in new[] { "status=lost", "status=open,", "status=0", "limit=0", "limit=201", "place=here" })
        {
            await Fails(await somebody.GetAsync($"/api/v1/reports?{question}"), HttpStatusCode.BadRequest, "invalid");
        }

        await Fails(await TryReport(somebody, Guid.NewGuid(), new { topic = "closed" }), HttpStatusCode.NotFound, "not_found");
        await Fails(await TryDecide(999_999_999, "done"), HttpStatusCode.NotFound, "not_found");
        Assert.Empty((await Get<ReportList>("reports", somebody)).Items);

        var report = await Report(somebody, place.Id, "other", new string('x', 1000));
        await Fails(await TryDecide(report.Id, "lost"), HttpStatusCode.BadRequest, "invalid");
        await Fails(await TryDecide(report.Id, "done", new string('x', 1001)), HttpStatusCode.BadRequest, "invalid");
        Assert.Equal(ReportStatus.Open, (await Current(report)).Status);
    }

    [Fact]
    public async Task Nobody_waits_for_a_change_of_the_catalog()
    {
        using var somebody = Somebody();
        var (place, target) = (await Create("Under construction"), await Create("Finished"));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var end = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Even of the very place: a merge locks its row against everything that refers to it.
        var change = Platform.Service<CatalogWriter>().Write(new("test", "import"), async change =>
        {
            await change.Merge(place.Id, target.Id);
            started.SetResult();
            await end.Task;
            return true;
        }, default);
        ReportInfo report;
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(30));
            report = await Report(somebody, place.Id).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(place.Id, report.Place.Id);
            await Decide(report.Id, "done").WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(change.IsCompleted);
        }
        finally
        {
            end.SetResult();
            await change;
        }

        var current = Assert.Single((await Get<ReportList>("reports", somebody)).Items);
        Assert.Equal((report.Id, target.Id, true), (current.Id, current.Place.Id, current.PlaceChanged));
    }
}
