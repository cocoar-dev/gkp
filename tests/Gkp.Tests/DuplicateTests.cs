using Gkp.Platform.Api;

namespace Gkp.Tests;

/// <summary>Places that a source has twice.</summary>
public sealed class DuplicateTests(Platform platform) : DeliveryTests(platform)
{
    private const string Second = "2026-02-01.0";
    private const string Third = "2026-03-01.0";
    private const string Phone = "+43 1 5550100";
    private const string Street = "Hauptstraße 12";

    private static Delivered Record(Region region, string id, double north, string? phone = Phone, string? street = Street, string category = "museum") =>
        new($"{region.Name}-{id}", Claims(region, "Example Collection", north, category, phone, street));

    private async Task<Guid> Shown(Delivered record) => (await Place(record.Id)).Id;

    [Fact]
    public async Task What_is_surely_the_same_becomes_one_place()
    {
        var region = NewRegion();
        Delivered[] records = [Record(region, "a", 0), Record(region, "b", 30, "01 5550100", "Hauptstr. 12")];
        var result = await Import(region, records);
        Assert.Equal((2, 1, 0), (result.Created, result.Merged, result.Open));
        var place = await Shown(records[0]);
        Assert.Equal(place, await Shown(records[1]));

        var sources = (await Get<PlaceSources>($"places/{place}/sources")).Records;
        Assert.Equal(2, sources.Count);
        Assert.Equal("same", Assert.Single(Assert.Single(sources, r => r.Evidence is not null).Evidence!).Verdict);

        Assert.Equal((2, 0, 0, 0), await Import(region, records, Second) is var again ? (again.Unchanged, again.Merged, again.Open, again.PlacesChanged) : default);
    }

    [Theory]
    [InlineData(0.8f)]
    [InlineData(1f)]
    public async Task A_merge_somebody_took_back_does_not_return(float confidence)
    {
        var region = NewRegion();
        Delivered[] records = [Record(region, "a", 0), Record(region, "b", 30)];
        await Import(region, records);
        var place = await Place(records[0].Id);
        var merged = (await Task.WhenAll(records.Select(r => PlaceOf(r.Id)))).Single(p => p != place.Id)!.Value;
        await Place(await Try(merged, "unmerge", new { expectedRevision = place.Revision }));
        Assert.Equal((0, 0), await Import(region, records, Second) is var again ? (again.Merged, again.Open) : default);
        Assert.NotEqual(await Shown(records[0]), await Shown(records[1]));

        // Another record that fits both joins one of them, and does not bring them together, not even as the better known place.
        records = [.. records, Record(region, "c", 15) with { Confidence = confidence }];
        Assert.Equal((1, 1, 0), await Import(region, records, Third) is var third ? (third.Created, third.Merged, third.Open) : default);
        Assert.NotEqual(await Shown(records[0]), await Shown(records[1]));
        Assert.Contains(await Shown(records[2]), new[] { await Shown(records[0]), await Shown(records[1]) });
    }

    [Theory]
    [InlineData("link", 1)]
    [InlineData("create", 2)]
    public async Task What_may_be_the_same_is_asked_once(string decision, int places)
    {
        var region = NewRegion();
        Delivered[] records = [Record(region, "a", 0), Record(region, "b", 30, phone: null)];
        for (var release = 1; release <= 2; release++)
        {
            Assert.Equal((0, 1), await Import(region, records, $"2026-0{release}-01.0") is var r ? (r.Merged, r.Open) : default);
        }

        var review = Assert.Single(await Task.WhenAll(records.Select(r => Review(r.Id))), r => r is not null)!;
        var candidate = Assert.Single(review.Candidates);
        Assert.Equal(("match", "uncertain", 1.0), (review.Kind, candidate.Evidence.Verdict, candidate.Evidence.Name));
        Assert.Equal(30, candidate.Evidence.Metres, 1.0);
        Assert.NotEqual(review.Place.Id, candidate.Place.Id);

        await Decide(review, decision, decision == "link" ? candidate.Place.Id : null);
        Assert.Equal((0, 0), await Import(region, records, Third) is var third ? (third.Merged, third.Open) : default);
        Assert.Equal(places, new[] { await Shown(records[0]), await Shown(records[1]) }.Distinct().Count());
    }

    [Fact]
    public async Task Another_kind_of_place_or_another_branch_is_no_question()
    {
        var region = NewRegion();
        Delivered[] records = [Record(region, "museum", 0), Record(region, "restaurant", 5, category: "restaurant"), Record(region, "branch", 90)];
        Assert.Equal((3, 0, 0), await Import(region, records) is var r ? (r.Created, r.Merged, r.Open) : default);
    }

    [Theory]
    [InlineData(Phone, 1, 0)]
    [InlineData(null, 0, 1)]
    public async Task A_place_whose_record_was_replaced_counts_too(string? phone, int merged, int open)
    {
        var region = NewRegion();
        await Import(region, [Record(region, "old", 0, phone)]);
        Assert.Equal((1, 1), await Import(region, [Record(region, "new", 0, phone)], Second) is var r ? (r.Matched, r.Missing) : default);
        // The place that stays is the new one, because its source is surer.
        Delivered[] records = [Record(region, "new", 0, phone), Record(region, "b", 30, phone) with { Confidence = 1 }];
        Assert.Equal((1, merged, open), await Import(region, records, Third) is var third ? (third.Created, third.Merged, third.Open) : default);
        Assert.Equal(merged == 1, await Shown(records[0]) == await Shown(records[1]));
    }

    [Fact]
    public async Task The_place_somebody_described_stays()
    {
        var region = NewRegion();
        Delivered[] records = [Record(region, "a", 0), Record(region, "b", 30)];
        await Import(region, records[..1]);
        var first = await Place(records[0].Id);
        await Edit(first, Entry("operating_status", "operational"));
        Assert.Equal((1, 1), await Import(region, records, Second) is var r ? (r.Created, r.Merged) : default);
        Assert.Equal((first.Id, first.Id), (await Shown(records[0]), await Shown(records[1])));
    }

    [Fact]
    public async Task Two_places_that_somebody_described_are_a_question()
    {
        var region = NewRegion();
        Delivered[] records = [Record(region, "a", 0), Record(region, "b", 80)];
        await Import(region, records);
        foreach (var record in records)
        {
            await Edit(await Place(record.Id), Entry("operating_status", "operational"));
        }

        // The source corrects the position of one of them.
        records[1] = Record(region, "b", 20);
        Assert.Equal((0, 1), await Import(region, records, Second) is var r ? (r.Merged, r.Open) : default);
        var review = Assert.Single(await Task.WhenAll(records.Select(r => Review(r.Id))), r => r is not null)!;
        Assert.Equal("same", Assert.Single(review.Candidates).Evidence.Verdict);
    }

    [Fact]
    public async Task An_open_question_gets_another_candidate()
    {
        var region = NewRegion();
        var entered = await Create("Example Collection", lat: region.Lat + 0.05, lon: region.Lon + 0.05);
        Delivered[] records = [Record(region, "a", 150), Record(region, "b", 170)];
        Assert.Equal((2, 0, 2), await Import(region, records) is var r ? (r.Created, r.Merged, r.Open) : default);
        var reviews = await Task.WhenAll(records.Select(r => Review(r.Id)));
        var review = Assert.Single(reviews, r => r!.Candidates.Count == 2)!;
        var other = Assert.Single(reviews, r => r!.Candidates.Count == 1)!;
        Assert.Equal([(other.Place.Id, "same"), (entered.Id, "uncertain")], review.Candidates.Select(c => (c.Place.Id, c.Evidence.Verdict)));
        Assert.Equal((0, 2), await Import(region, records, Second) is var again ? (again.Merged, again.Open) : default);
        Assert.Equal(2, (await Review(review.Record.ExternalId))!.Candidates.Count);
    }

    /// <summary>Within one import nobody counts the new places. Comparing each with all of them would take minutes.</summary>
    [Fact]
    public async Task The_first_import_of_a_large_region_is_fast()
    {
        var region = NewRegion();
        var records = Enumerable.Range(0, 20_000).Select(i => new Delivered($"{region.Name}-{i}", new
        {
            name = $"Example Branch {i % 200}",
            position = region.Point((i / 100 * 50) - 5_000, (i % 100 * 70) - 3_500),
            source_category = new[] { "arts_and_entertainment", "museum" },
        })).ToArray();
        var result = await Import(region, records);
        Assert.Equal((20_000, 0), (result.Created, result.Merged));
        Assert.True(result.Seconds < 30, $"{result.Seconds} s");
    }
}
