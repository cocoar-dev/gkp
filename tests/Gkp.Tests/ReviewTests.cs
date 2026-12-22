using System.Net;
using Gkp.Platform.Api;

namespace Gkp.Tests;

public sealed class ReviewTests(Platform platform) : DeliveryTests(platform)
{
    private const string Second = "2026-02-01.0";
    private const string Third = "2026-03-01.0";
    private const string Fourth = "2026-04-01.0";

    /// <summary>A record that may be the entered place 150 m away or not.</summary>
    private async Task<(Region Region, PlaceProfile Entered, Delivered Record)> Uncertain()
    {
        var region = NewRegion();
        var entered = await Create("Harbour Gallery", lat: region.Lat + 0.05, lon: region.Lon + 0.05);
        var record = new Delivered($"{region.Name}-u", Claims(region, "Harbour Gallery", 150, phone: "+43 1 5550100"));
        var result = await Import(region, [record]);
        Assert.Equal((0, 0, 1), (result.Created, result.Matched, result.Open));
        return (region, entered, record);
    }

    /// <summary>A linked record that turned into something else.</summary>
    private async Task<(Region Region, PlaceProfile Before, Delivered Record)> Replaced()
    {
        var region = NewRegion();
        var id = $"{region.Name}-c";
        await Import(region, [new(id, Claims(region, "Restaurant Luigi", category: "restaurant", phone: "+43 1 5550100"))]);
        var before = await Place(id);
        var record = new Delivered(id, Claims(region, "Burger Palace", category: "fast_food_restaurant", phone: "+43 1 5550199"));
        var result = await Import(region, [record], Second);
        Assert.Equal((0, 0, 1, 0), (result.Created, result.Changed, result.Open, result.PlacesChanged));
        return (region, before, record);
    }

    private static Delivered Slightly(Delivered record, Region region, string name, double north = 0, string category = "museum") =>
        record with { Claims = Claims(region, name, north, category, "+43 1 5550177") };

    [Fact]
    public async Task An_uncertain_record_waits_unpublished()
    {
        var (region, entered, record) = await Uncertain();
        Assert.Null(await PlaceOf(record.Id));
        Assert.Null((await Get(entered.Id)).Place!.Phone);
        var review = (await Review(record.Id))!;
        Assert.Equal(("match", null, null, null), (review.Kind, review.Proposed, review.Place, review.Record.PlaceId));
        var candidate = Assert.Single(review.Candidates);
        Assert.Equal((entered.Id, "uncertain", 1.0), (candidate.Place.Id, candidate.Evidence.Verdict, candidate.Evidence.Name));
        Assert.Equal(150, candidate.Evidence.Metres, 1.0);

        // The same question is asked once.
        Assert.Equal((1, 0), await Import(region, [record], Second) is var r ? (r.Open, r.Unchanged) : default);
        Assert.Equal(review.Id, (await Review(record.Id))!.Id);
        Assert.Contains((await Get<ReviewList>("reviews?kind=match&limit=200")).Items, i => i.Id == review.Id);
        Assert.DoesNotContain((await Get<ReviewList>("reviews?kind=continuity&limit=200")).Items, i => i.Id == review.Id);
        await Fails(await Editor.GetAsync("/api/v1/reviews?kind=other"), HttpStatusCode.BadRequest, "invalid");
        await Fails(await Editor.GetAsync("/api/v1/reviews?limit=0"), HttpStatusCode.BadRequest, "invalid");
    }

    [Fact]
    public async Task Linking_holds_for_the_next_import()
    {
        var (region, entered, record) = await Uncertain();
        var review = (await Review(record.Id))!;
        await Decide(review, "link", entered.Id);
        var place = await Place(record.Id);
        Assert.Equal((entered.Id, "+43 1 5550100"), (place.Id, place.Phone));
        var linked = Assert.Single((await Get<PlaceSources>($"places/{entered.Id}/sources")).Records);
        Assert.Equal(("manual", "Test Editor", 1), (linked.LinkKind, linked.LinkedBy, linked.Evidence!.Count));
        Assert.Equal("review", (await Get<HistoryItem[]>($"places/{entered.Id}/history"))[0].Action);
        await Fails(await TryDecide(review.Id, "dismiss"), HttpStatusCode.NotFound, "not_found");

        Assert.Equal((1, 0), await Import(region, [record], Second) is var same ? (same.Unchanged, same.Open) : default);
        Assert.Equal((1, 0), await Import(region, [Slightly(record, region, "Harbour Gallery", 160)], Third) is var r ? (r.Changed, r.Open) : default);
        Assert.Equal((entered.Id, "+43 1 5550177"), ((await Place(record.Id)).Id, (await Place(record.Id)).Phone));
    }

    [Fact]
    public async Task Creating_holds_for_the_next_import()
    {
        var (region, entered, record) = await Uncertain();
        await Decide(await Review(record.Id), "create");
        var place = await Place(record.Id);
        Assert.NotEqual(entered.Id, place.Id);
        Assert.Equal((1, 0), await Import(region, [Slightly(record, region, "Harbour Gallery", 140)], Second) is var r ? (r.Changed, r.Open) : default);
        Assert.Equal(place.Id, await PlaceOf(record.Id));
    }

    [Fact]
    public async Task Dismissing_holds_until_the_record_is_something_else()
    {
        var (region, _, record) = await Uncertain();
        await Decide(await Review(record.Id), "dismiss");
        Assert.Equal((1, 0, 0), await Import(region, [record], Second) is var a ? (a.Unchanged, a.Open, a.Created) : default);
        Assert.Equal((1, 0, 0), await Import(region, [Slightly(record, region, "Harbour Gallery", 140)], Third) is var b ? (b.Changed, b.Open, b.Created) : default);
        Assert.Null(await PlaceOf(record.Id));
        // Gone and back: still not wanted.
        await Import(region, [new($"{region.Name}-other", Claims(region, "Elsewhere", 900))], Third);
        await Import(region, [Slightly(record, region, "Harbour Gallery", 140)], Third);
        Assert.Null(await PlaceOf(record.Id));

        Assert.Equal(1, (await Import(region, [new(record.Id, Claims(region, "Clock Tower", 60))], Fourth)).Created);
        Assert.Equal("Clock Tower", (await Place(record.Id)).Name);
    }

    [Fact]
    public async Task A_question_follows_its_record()
    {
        var (region, entered, record) = await Uncertain();
        var first = (await Review(record.Id))!;
        Assert.Equal(1, (await Import(region, [Slightly(record, region, "Harbour Gallery", 155)], Second)).Open);
        var second = (await Review(record.Id))!;
        Assert.NotEqual(first.Id, second.Id);
        await Fails(await TryDecide(first.Id, "create"), HttpStatusCode.NotFound, "not_found");
        Assert.Equal("obsolete", await Platform.Scalar<string>($"select decision from catalog.review where id = {first.Id}"));

        // Gone, and back with the same content: asked again.
        await Import(region, [new($"{region.Name}-other", Claims(region, "Elsewhere", 900))], Second);
        Assert.Null(await Review(record.Id));
        Assert.Equal(1, (await Import(region, [Slightly(record, region, "Harbour Gallery", 155)], Second)).Open);
        // Clear now: nobody has to answer.
        Assert.Equal((1, 0), await Import(region, [Slightly(record, region, "Harbour Gallery", 5)], Third) is var r ? (r.Matched, r.Open) : default);
        Assert.Equal(entered.Id, await PlaceOf(record.Id));
        Assert.Null(await Review(record.Id));
    }

    [Fact]
    public async Task Several_records_for_one_place_all_wait()
    {
        var region = NewRegion();
        var entered = await Create("Corner Museum", lat: region.Lat + 0.05, lon: region.Lon + 0.05);
        Delivered[] records = [new($"{region.Name}-1", Claims(region, "Corner Museum", 5)), new($"{region.Name}-2", Claims(region, "Corner Museum", -5))];
        Assert.Equal((0, 0, 2), await Import(region, records) is var r ? (r.Created, r.Matched, r.Open) : default);
        foreach (var record in records)
        {
            var candidate = Assert.Single((await Review(record.Id))!.Candidates);
            Assert.Equal((entered.Id, "same"), (candidate.Place.Id, candidate.Evidence.Verdict));
            Assert.Contains("several_records", candidate.Evidence.Reasons);
        }

        await Decide(await Review(records[0].Id), "link", entered.Id);
        await Decide(await Review(records[1].Id), "link", entered.Id);
        Assert.Equal(2, (await Get<PlaceSources>($"places/{entered.Id}/sources")).Records.Count);
        Assert.Equal((2, 0), await Import(region, records, Second) is var again ? (again.Unchanged, again.PlacesChanged) : default);
    }

    [Fact]
    public async Task A_question_shows_what_became_of_the_candidates()
    {
        var (region, entered, record) = await Uncertain();
        var target = await Create("Harbour Art Gallery", lat: region.Lat + 0.06, lon: region.Lon + 0.05);
        target = await Merge(entered, target.Id);
        await Place(await Try(target.Id, "withdraw", new { expectedRevision = target.Revision }));
        var review = (await Review(record.Id))!;
        var candidate = Assert.Single(review.Candidates);
        Assert.Equal(target.Id, candidate.Place.Id);
        Assert.Contains("withdrawn", candidate.Evidence.Reasons);
        await Fails(await TryDecide(review.Id, "link", entered.Id), HttpStatusCode.Conflict, "conflict");
        await Fails(await TryDecide(review.Id, "link", Guid.NewGuid()), HttpStatusCode.Conflict, "conflict");
        await Fails(await TryDecide(review.Id, "link"), HttpStatusCode.BadRequest, "invalid");
        await Fails(await TryDecide(review.Id, "create", target.Id), HttpStatusCode.BadRequest, "invalid");
        await Fails(await TryDecide(review.Id, "keep"), HttpStatusCode.Conflict, "conflict");
        await Fails(await TryDecide(review.Id, "obsolete"), HttpStatusCode.BadRequest, "invalid");
        await Decide(review, "link", target.Id);
        Assert.Equal(Resolution.Withdrawn, (await Get(target.Id)).Resolution);
    }

    [Fact]
    public async Task Doubt_about_a_known_record_keeps_the_old_claims()
    {
        var (region, before, record) = await Replaced();
        Assert.Equal(("Restaurant Luigi", before.Revision), ((await Get(before.Id)).Place!.Name, (await Get(before.Id)).Place!.Revision));
        var review = (await Review(record.Id))!;
        Assert.Equal(("continuity", before.Id, "Burger Palace", "Restaurant Luigi"),
            (review.Kind, review.Place!.Id, review.Proposed!["name"].GetString(), review.Record.Claims["name"].GetString()));
        Assert.Empty(review.Candidates);

        // Asked once, also when only the confidence differs.
        Assert.Equal(1, (await Import(region, [record with { Confidence = 0.4f }], Third)).Open);
        Assert.Equal(review.Id, (await Review(record.Id))!.Id);
        // Back to the old content: nothing to ask.
        Assert.Equal((0, 1), await Import(region, [new(record.Id, Claims(region, "Restaurant Luigi", category: "restaurant", phone: "+43 1 5550100"))], Fourth) is var r ? (r.Open, r.Unchanged) : default);
        Assert.Null(await Review(record.Id));
        Assert.Equal(before.Id, await PlaceOf(record.Id));
    }

    [Fact]
    public async Task A_doubted_record_that_disappears_asks_nothing()
    {
        var (region, before, record) = await Replaced();
        await Import(region, [new($"{region.Name}-other", Claims(region, "Elsewhere", 900))], Third);
        Assert.Null(await Review(record.Id));
        Assert.Equal("Restaurant Luigi", (await Get(before.Id)).Place!.Name);
        Assert.Equal(1, (await Import(region, [record], Third)).Open);
    }

    [Fact]
    public async Task Keeping_takes_the_new_claims()
    {
        var (region, before, record) = await Replaced();
        await Fails(await TryDecide((await Review(record.Id))!.Id, "link", before.Id), HttpStatusCode.Conflict, "conflict");
        await Decide(await Review(record.Id), "keep");
        var place = await Place(record.Id);
        Assert.Equal((before.Id, "Burger Palace", Second), (place.Id, place.Name, place.Facts["name"].Source.Release));
        Assert.Equal((1, 0, 0), await Import(region, [record], Third) is var r ? (r.Unchanged, r.Open, r.PlacesChanged) : default);
    }

    [Fact]
    public async Task A_successor_gets_a_place_of_its_own()
    {
        var (region, before, record) = await Replaced();
        await Decide(await Review(record.Id), "create");
        var successor = await Place(record.Id);
        Assert.NotEqual(before.Id, successor.Id);
        Assert.Equal(("Burger Palace", "+43 1 5550199"), (successor.Name, successor.Phone));

        // The predecessor keeps what was said about it.
        var predecessor = (await Get(before.Id)).Place!;
        Assert.Equal(("Restaurant Luigi", "+43 1 5550100", before.Revision), (predecessor.Name, predecessor.Phone, predecessor.Revision));
        Assert.True(Assert.Single((await Get<PlaceSources>($"places/{before.Id}/sources")).Records).Missing);

        var slightly = Slightly(record, region, "Burger Palace", 5, "fast_food_restaurant");
        Assert.Equal((1, 0, 0), await Import(region, [slightly], Third) is var r ? (r.Changed, r.Open, r.Created) : default);
        Assert.Equal((successor.Id, "+43 1 5550177"), ((await Place(record.Id)).Id, (await Place(record.Id)).Phone));
        Assert.Equal(before.Revision, (await Get(before.Id)).Place!.Revision);
    }

    [Fact]
    public async Task A_record_can_move_to_another_place()
    {
        var region = NewRegion();
        var id = $"{region.Name}-c";
        await Import(region, [new(id, Claims(region, "Restaurant Luigi", category: "restaurant"))]);
        var before = await Place(id);
        var other = await Create("Burger Palace", "fast_food", region.Lat + 0.05, region.Lon + 0.05);
        var record = new Delivered(id, Claims(region, "Burger Palace", category: "fast_food_restaurant", phone: "+43 1 5550199"));
        await Import(region, [record], Second);
        var review = (await Review(id))!;
        Assert.Equal(other.Id, Assert.Single(review.Candidates).Place.Id);
        await Decide(review, "link", other.Id);
        Assert.Equal((other.Id, "+43 1 5550199"), ((await Place(id)).Id, (await Place(id)).Phone));
        Assert.Equal("Restaurant Luigi", (await Get(before.Id)).Place!.Name);
        Assert.Equal((1, 0), await Import(region, [record], Third) is var r ? (r.Unchanged, r.Open) : default);
    }

    [Fact]
    public async Task A_successor_can_be_dismissed()
    {
        var (region, before, record) = await Replaced();
        await Decide(await Review(record.Id), "dismiss");
        Assert.Null(await PlaceOf(record.Id));
        Assert.Equal("Restaurant Luigi", (await Get(before.Id)).Place!.Name);
        Assert.Equal((1, 0, 0), await Import(region, [record], Third) is var r ? (r.Unchanged, r.Open, r.Created) : default);
        // The first one is back under its identifier, and its place is free.
        await Import(region, [new(record.Id, Claims(region, "Restaurant Luigi", category: "restaurant", phone: "+43 1 5550100"))], Fourth);
        Assert.Equal(before.Id, await PlaceOf(record.Id));
    }
}
