using System.Net;
using System.Net.Http.Json;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Gkp.Platform.Hosting;

namespace Gkp.Tests;

public sealed class ActivityTests(Platform platform) : DeliveryTests(platform)
{
    private const string AllKinds = "create,edit,merge,unmerge,withdraw,reinstate,import,resolve,expire,review,report,report_done,report_declined,report_open,seal,reject";

    private HttpClient? _admin;

    private HttpClient Admin => _admin ??= Platform.Host.User("admin", "edit");

    private Task<ActivityAnswer> Activity(string question = "", HttpClient? client = null) => Get<ActivityAnswer>($"admin/activity?{question}", client ?? Admin);

    /// <summary>What was done to a place, the first thing first.</summary>
    private async Task<IReadOnlyList<ActivityItem>> Of(Guid place) => [.. (await Activity("limit=200")).Items.Where(i => i.Place?.Id == place).Reverse()];

    private async Task<PlaceProfile> Change(PlaceProfile place, string action, string? note = null) =>
        await Place(await Try(place.Id, action, new { expectedRevision = place.Revision, note }));

    private async Task<long> Report(PlaceProfile place, string text)
    {
        using var somebody = Platform.Host.WithToken(PlatformHost.Token(["suggest"], user: "reporter", name: "Kim Example"));
        var answer = await somebody.PostAsJsonAsync($"/api/v1/places/{place.Id}/reports", new { topic = "other", text });
        Assert.Equal(HttpStatusCode.Created, answer.StatusCode);
        return (await Read<ReportInfo>(answer)).Id;
    }

    private async Task Decide(long report, string status, string? note = null) =>
        Assert.Equal(HttpStatusCode.OK, (await Editor.PostAsJsonAsync($"/api/v1/reports/{report}/decide", new { status, note })).StatusCode);

    [Fact]
    public async Task Tells_what_was_done_to_a_place()
    {
        var place = await Create("Watched");
        var edited = await Edit(place, Entry("phone", "+43 1 5550100"));
        var withdrawn = await Change(edited, "withdraw", "Twice here");
        var back = await Change(withdrawn, "reinstate");
        var report = await Report(back, "The door is locked");
        await Decide(report, "declined", "It was a holiday");
        await Decide(report, "open");
        await Decide(report, "done");

        var done = await Of(place.Id);
        Assert.Equal(["create", "edit", "withdraw", "reinstate", "report", "report_declined", "report_open", "report_done"], done.Select(i => i.Kind));
        Assert.All(done, i => Assert.Equal("Watched", i.Place!.Name));
        Assert.All(done, i => Assert.Null(i.Batch));
        Assert.Equal([place.Revision, edited.Revision, withdrawn.Revision, back.Revision], done.Take(4).Select(i => i.Revision!.Value));
        Assert.All(done.Skip(4), i => Assert.Equal((report, (long?)null), (i.Report, i.Revision)));
        Assert.Equal("Twice here", done[2].Note);
        Assert.Equal(("Kim Example", "The door is locked"), (done[4].Actor, done[4].Note));
        Assert.Equal(("Test Editor", "It was a holiday"), (done[5].Actor, done[5].Note));

        // Nobody checked a report, so what it says is for editors only.
        using var admin = Platform.Host.User("admin");
        var seen = (await Activity("kind=report,report_declined,withdraw", admin)).Items.Where(i => i.Place?.Id == place.Id);
        Assert.Equal([null, null, "Twice here"], seen.Select(i => i.Note));
    }

    [Fact]
    public async Task Names_a_merged_place_as_the_one_it_is_now()
    {
        var (one, other) = (await Create("Former"), await Create("Lasting"));
        var merged = await Merge(one, other.Id);
        Assert.Empty(await Of(one.Id));
        Assert.Equal(["create", "create", "merge"], (await Of(other.Id)).Select(i => i.Kind));

        await Place(await Try(one.Id, "unmerge", new { expectedRevision = merged.Revision }));
        Assert.Equal([("create", "Former"), ("merge", "Former"), ("unmerge", "Former")], (await Of(one.Id)).Select(i => (i.Kind, i.Place!.Name)));
    }

    [Fact]
    public async Task Tells_what_became_of_a_batch()
    {
        var region = NewRegion();
        var rejected = await Seal(region, [new($"{region.Name}-a", Claims(region, "Sample A"))]);
        Assert.Equal(HttpStatusCode.OK, (await Publisher.PostAsJsonAsync($"/api/v1/batches/{rejected.Id}/reject", new { note = "Too few" })).StatusCode);
        var published = await Publish(await Seal(region, [new($"{region.Name}-a", Claims(region, "Sample A"))], "2026-02-01.0"), force: true);

        var done = (await Activity("kind=import,seal,reject&limit=200")).Items.Where(i => i.Batch == rejected.Id || i.Batch == published.Id).Reverse().ToList();
        Assert.Equal(
            [("seal", rejected.Id, null), ("reject", rejected.Id, null), ("seal", published.Id, null), ("import", published.Id, published.PublishedRevision)],
            done.Select(i => (i.Kind, i.Batch!.Value, i.Revision)));
        Assert.Equal([$"overture 2026-01-01.0 {region.Name}", "Too few", $"overture 2026-02-01.0 {region.Name}", $"overture 2026-02-01.0 {region.Name}"], done.Select(i => i.Note));
        Assert.All(done, i => Assert.Null(i.Place));
    }

    [Fact]
    public async Task Pages_neither_skip_nor_repeat_what_has_the_same_time()
    {
        var region = NewRegion();
        for (var i = 0; i < 4; i++)
        {
            await Decide(await Report(await Create($"Paged {i}"), "Same time"), "done");
            await Seal(region, [new($"{region.Name}-{i}", Claims(region, $"Paged {i}"))]);
        }

        await Platform.Scalar<object>("""
            with moment as (select date_trunc('second', now()) + interval '0.123456 seconds' as at),
              a as (update catalog.revision set created_at = at from moment returning 1),
              b as (update inbox.report set reported_at = at from moment returning 1),
              c as (update inbox.report_decision set decided_at = at from moment where id % 2 = 0 returning 1),
              d as (update catalog.batch set sealed_at = at from moment returning 1)
            select count(*) from a
            """);
        var all = await Activity("limit=200");
        Assert.Null(all.Next);
        Assert.True(all.Items.Count >= 16);
        Assert.Equal(all.Items.Select(i => i.At).OrderDescending(), all.Items.Select(i => i.At));
        foreach (var limit in new[] { 1, 3, all.Items.Count })
        {
            List<ActivityItem> paged = [];
            for (string? next = ""; next is not null;)
            {
                var page = await Activity($"limit={limit}&before={next}");
                Assert.InRange(page.Items.Count, 1, limit);
                paged.AddRange(page.Items);
                next = page.Next;
            }

            Assert.Equal(all.Items, paged);
        }
    }

    [Fact]
    public async Task Filters_by_name_and_kind()
    {
        var place = await Create("Filtered");
        await Edit(place, Entry("phone", "+43 1 5550100"));
        await Report(place, "Filtered");
        Assert.All((await Activity("actor=Kim%20Example")).Items, i => Assert.Equal(("report", "Kim Example"), (i.Kind, i.Actor)));
        Assert.Empty((await Activity("actor=kim")).Items);
        Assert.Equal(["edit", "report"], (await Activity("kind=edit,%20report&limit=200")).Items.Select(i => i.Kind).Distinct().Order());
        Assert.Empty((await Activity("actor=Kim%20Example&kind=edit")).Items);
        Assert.Equal((await Activity("limit=200")).Items.Count(i => i.Kind != "check"), (await Activity($"limit=200&kind={AllKinds}")).Items.Count);
        var first = await Activity("kind=edit,report&limit=1");
        Assert.Equal("edit", (await Activity($"kind=edit,report&limit=1&before={first.Next}")).Items[0].Kind);

        foreach (var question in new[] { "kind=lost", "kind=edit,", "limit=0", "limit=201", "before=x", "before=MSAy", "before=LTEgMCAx", "before=%C3%A4" })
        {
            await Fails(await Admin.GetAsync($"/api/v1/admin/activity?{question}"), HttpStatusCode.BadRequest, "invalid");
        }
    }

    /// <summary>The migration finds the places of the changes that were made before it as the writer names them today.</summary>
    [Fact]
    public async Task Older_changes_get_their_place()
    {
        var region = NewRegion();
        await Import(region, [new($"{region.Name}-a", Claims(region, "Sample House"))]);
        await Import(region, [new($"{region.Name}-a", Claims(region, "Sample House")), new($"{region.Name}-b", Claims(region, "Sample Hause", 60))], "2026-02-01.0");
        if (await Review($"{region.Name}-b") is { } review)
        {
            await Decide(review, "create");
        }

        var (a, b, c) = (await Create("First", more: Entry("phone", "+43 1 5550100")), await Create("Second"), await Create("Third"));
        b = await Merge(a, b.Id);
        // The entry is one of the first place, and the change is about the second one.
        b = await Retract(b, "phone");
        c = await Merge(b, c.Id);
        await Place(await Try(a.Id, "unmerge", new { expectedRevision = c.Revision }));
        await Change(await Change((await Get(c.Id)).Place!, "withdraw"), "reinstate");
        await Edit((await Get(c.Id)).Place!, Entry("phone", "+43 1 5550101"));

        const string Places = "select string_agg(concat_ws(' ', id, action, place_id), ', ' order by id) from catalog.revision";
        const string Mark = "-- For the changes until now";
        var script = Migration.All.Single(m => m.Name == "0012_administration").Script;
        await using var connection = await Database.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var written = await connection.Scalar<string>(Places, default);
        Assert.Equal(0, await connection.Scalar<long>(
            "select count(*) from catalog.revision where (place_id is null) <> (action in ('import', 'resolve', 'expire', 'check'))", default));
        await connection.Execute("update catalog.revision set place_id = null", default);
        await connection.Execute(script[script.IndexOf(Mark, StringComparison.Ordinal)..], default);
        Assert.Equal(written, await connection.Scalar<string>(Places, default));
    }
}
