using System.Net;
using System.Net.Http.Json;
using Gkp.Platform.Api;

namespace Gkp.Tests;

public sealed class MergeTests(Platform platform) : PlatformTests(platform)
{
    [Fact]
    public async Task A_merged_place_redirects_and_contributes()
    {
        var place = await Create("Twin", more: Entry("phone", "+43 1 5550100"));
        var target = await Create("Twin");
        var merged = await Merge(place, target.Id);
        Assert.Equal((target.Id, "+43 1 5550100"), (merged.Id, merged.Phone));

        var answer = await Get(place.Id);
        Assert.Equal((Resolution.Redirected, place.Id, target.Id), (answer.Resolution, answer.Id, answer.Place!.Id));
        Assert.Equal(target.Id, Assert.Single((await Get<SearchAnswer>("places?q=twin")).Items).Id);
        Assert.Equal(place.Id, Assert.Single((await Get<PlaceSources>($"places/{target.Id}/sources")).Merged).Id);
        await Fails(await TryEdit(place.Id, merged.Revision, [Entry("name", "Other")]), HttpStatusCode.Conflict, "conflict");
        await Fails(await Try(target.Id, "merge", new { expectedRevision = merged.Revision, into = place.Id }), HttpStatusCode.Conflict, "conflict");
        await Fails(await Try(target.Id, "merge", new { expectedRevision = merged.Revision, into = target.Id }), HttpStatusCode.Conflict, "conflict");
    }

    [Fact]
    public async Task Merges_in_opposite_directions_leave_one_place()
    {
        for (var round = 0; round < 10; round++)
        {
            var (a, b) = (await Create($"Left {round}"), await Create($"Right {round}"));
            var answers = await Task.WhenAll(
                Try(a.Id, "merge", new { expectedRevision = a.Revision, into = b.Id }),
                Try(b.Id, "merge", new { expectedRevision = b.Revision, into = a.Id }));
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(r => r.StatusCode).Order());
            Assert.Single([await Get(a.Id), await Get(b.Id)], p => p.Resolution == Resolution.Active);
        }
    }

    [Fact]
    public async Task Undoing_a_merge_makes_references_from_that_time_ambiguous()
    {
        var a = await Create("Separate A", more: Entry("phone", "+43 1 5550101"));
        var b = await Create("Separate B");
        var merged = await Merge(a, b.Id);
        Assert.Equal("+43 1 5550101", merged.Phone);

        // Seen is the target, so its revision counts.
        await Fails(await Try(a.Id, "unmerge", new { expectedRevision = a.Revision }), HttpStatusCode.Conflict, "revision_changed");
        var restored = await Place(await Try(a.Id, "unmerge", new { expectedRevision = merged.Revision }));
        Assert.Equal((a.Id, "Separate A"), (restored.Id, restored.Name));
        Assert.Null((await Get(b.Id)).Place!.Phone);

        var during = await Get(b.Id, merged.Revision);
        Assert.Equal(Resolution.Ambiguous, during.Resolution);
        Assert.Equal([b.Id, a.Id], during.Candidates!.Select(c => c.Id));
        Assert.Null(during.Place);
        Assert.Equal(Resolution.Active, (await Get(b.Id, b.Revision)).Resolution);
        Assert.Equal(Resolution.Active, (await Get(b.Id, restored.Revision)).Resolution);
        Assert.Equal(Resolution.Active, (await Get(a.Id, merged.Revision)).Resolution);
        await Fails(await Try(a.Id, "unmerge", new { expectedRevision = restored.Revision }), HttpStatusCode.Conflict, "conflict");
    }

    [Fact]
    public async Task Merged_places_move_along()
    {
        var (a, b, c) = (await Create("Chain A", more: Entry("email", "a@chain.example")), await Create("Chain B"), await Create("Chain C"));
        b = await Merge(a, b.Id);
        var into = await Merge(b, c.Id);
        Assert.Equal("a@chain.example", into.Email);
        Assert.Equal((Resolution.Redirected, c.Id), ((await Get(a.Id)).Resolution, (await Get(a.Id)).Place!.Id));
        // Whoever picked B meanwhile may have meant A, but both are C today.
        Assert.Equal(Resolution.Redirected, (await Get(b.Id, b.Revision)).Resolution);

        // Changed twice in one revision: B gets its own facts back and is no longer merged.
        await Place(await Try(b.Id, "unmerge", new { expectedRevision = into.Revision }));
        var alone = (await Get(b.Id)).Place!;
        Assert.Null(alone.Email);
        Assert.Equal([b.Id, c.Id], (await Get(b.Id, b.Revision)).Candidates!.Select(p => p.Id));
        await Edit(alone, Entry("name", "Chain B again"));
        Assert.Equal(["edit", "unmerge", "merge", "merge", "create"], (await Get<HistoryItem[]>($"places/{b.Id}/history")).Select(h => h.Action));
    }

    [Fact]
    public async Task Confirming_covers_every_record_of_a_source()
    {
        var (a, b) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        object Claims(string name) => new { name, category = "museum", position = At(48.2, 16.37) };
        await Platform.Import("overture", "m", Vienna, ("m1", a, Claims("Double one")), ("m2", b, Claims("Double two")));
        await Merge((await Get(a)).Place!, b);
        var place = await Edit((await Get(b)).Place!, Entry("name", "The one"));
        Assert.Empty(place.Conflicts);
    }

    [Fact]
    public async Task Resolves_many_at_once()
    {
        var (a, b) = (await Create("Many A"), await Create("Many B"));
        await Merge(a, b.Id);
        var unknown = Guid.NewGuid();
        var response = await Reader.PostAsJsonAsync("/api/v1/places/resolve", new { items = new object[] { new { id = b.Id }, new { id = unknown }, new { id = a.Id }, new { id = b.Id, revision = 1 } } });
        var answer = await Read<ResolveAnswer>(response);
        Assert.Equal([Resolution.Active, Resolution.UnknownId, Resolution.Redirected, Resolution.Active], answer.Items.Select(i => i.Resolution));
        Assert.All(answer.Items, i => Assert.Equal(answer.Revision, i.Revision));

        var missing = await Reader.GetAsync($"/api/v1/places/{unknown}");
        Assert.Equal((HttpStatusCode.NotFound, Resolution.UnknownId), (missing.StatusCode, (await Read<PlaceAnswer>(missing)).Resolution));
        await Fails(
            await Reader.PostAsJsonAsync("/api/v1/places/resolve", new { items = Enumerable.Range(0, 201).Select(_ => new { id = unknown }) }),
            HttpStatusCode.BadRequest, "invalid");
    }
}
