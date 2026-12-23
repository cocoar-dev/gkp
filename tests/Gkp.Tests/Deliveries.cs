using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gkp.Platform.Api;
using Npgsql;

namespace Gkp.Tests;

/// <summary>A record as an import tool delivers it.</summary>
public sealed record Delivered(string Id, object Claims, float? Confidence = 0.8f);

/// <summary>Base of the tests that deliver, seal and publish. Each test takes a region of its own, far from the others.</summary>
public abstract class DeliveryTests(Platform platform) : PlatformTests(platform)
{
    private static int _regions;

    private HttpClient? _publisher;

    protected HttpClient Publisher => _publisher ??= Platform.Host.User("edit", "publish");

    protected NpgsqlDataSource Database => Platform.Service<NpgsqlDataSource>();

    /// <summary>A name and the south-west corner of an area of 0.1 degrees.</summary>
    protected sealed record Region(string Name, double Lat, double Lon)
    {
        public double[] Area => [Lon, Lat, Lon + 0.1, Lat + 0.1];

        /// <summary>A point in metres from the middle of the area.</summary>
        public object Point(double north, double east = 0) =>
            At(Math.Round(Lat + 0.05 + (north / 111_195.0), 6), Math.Round(Lon + 0.05 + (east / (111_195.0 * Math.Cos(Lat * Math.PI / 180))), 6));
    }

    protected static Region NewRegion()
    {
        var nr = Interlocked.Increment(ref _regions);
        return new($"region-{nr}", 40 + (nr % 40 * 0.5), 5 + (nr / 40 * 0.5));
    }

    protected static object Claims(Region region, string name, double north = 0, string category = "museum", string? phone = null, string? street = null) => new
    {
        name,
        position = region.Point(north),
        source_category = new[] { "arts_and_entertainment", category },
        phone,
        address = street is null ? null : new { street },
        source_datasets = new[] { new { dataset = "sample", license = "CC0-1.0" } },
    };

    protected static async Task<long> Deliver(
        NpgsqlDataSource database, string region, double[] area, IReadOnlyList<Delivered> records, string release = "2026-01-01.0", string source = "overture",
        bool complete = true)
    {
        await using var connection = await database.OpenConnectionAsync();
        await using var open = new NpgsqlCommand("""
            insert into intake.batch (source_key, release, region, area, tool) values ($1, $2, $3, st_makeenvelope($4, $5, $6, $7, 4326), 'test') returning id
            """, connection)
        {
            Parameters =
            {
                new() { Value = source }, new() { Value = release }, new() { Value = region },
                new() { Value = area[0] }, new() { Value = area[1] }, new() { Value = area[2] }, new() { Value = area[3] },
            },
        };
        var id = (long)(await open.ExecuteScalarAsync())!;
        await using var insert = new NpgsqlCommand("""
            insert into intake.record (batch_id, external_id, claims, confidence)
            select $1, r.id, r.claims, r.confidence from unnest($2::text[], $3::jsonb[], $4::real[]) r (id, claims, confidence)
            """, connection)
        {
            Parameters =
            {
                new() { Value = id }, new() { Value = records.Select(r => r.Id).ToArray() },
                new() { Value = records.Select(r => r.Claims as string ?? JsonSerializer.Serialize(r.Claims)).ToArray(), NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Jsonb },
                new() { Value = records.Select(r => r.Confidence).ToArray() },
            },
        };
        await insert.ExecuteNonQueryAsync();
        if (complete)
        {
            await using var finish = new NpgsqlCommand("update intake.batch set completed_at = now(), record_count = $2 where id = $1", connection)
            {
                Parameters = { new() { Value = id }, new() { Value = records.Count } },
            };
            await finish.ExecuteNonQueryAsync();
        }

        return id;
    }

    protected Task<long> Deliver(Region region, IReadOnlyList<Delivered> records, string release = "2026-01-01.0", string source = "overture", bool complete = true) =>
        Deliver(Database, region.Name, region.Area, records, release, source, complete);

    protected async Task<BatchInfo> Seal(long delivery)
    {
        var response = await Publisher.PostAsync($"/api/v1/intake/{delivery}/seal", null);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{await response.Content.ReadAsStringAsync()} {Platform.Host.Log.All}");
        return await Read<BatchInfo>(response);
    }

    protected async Task<BatchInfo> Seal(Region region, IReadOnlyList<Delivered> records, string release = "2026-01-01.0", string source = "overture") =>
        await Seal(await Deliver(region, records, release, source));

    protected Task<HttpResponseMessage> TryPublish(long batch, bool force = false) => Publisher.PostAsJsonAsync($"/api/v1/batches/{batch}/publish", new { force });

    /// <summary>The batch once the background is done with it. Waits longer than any test allows an import to take: how fast it was, the test decides.</summary>
    protected async Task<BatchInfo> Finished(long batch, HttpClient? client = null)
    {
        for (var attempt = 0; attempt < 3_600; attempt++)
        {
            var info = await Get<BatchInfo>($"batches/{batch}", client ?? Publisher);
            if (info.Status != BatchStatus.Publishing)
            {
                return info;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException($"Batch {batch} is still being published.");
    }

    protected async Task<BatchInfo> Publish(BatchInfo batch, bool force = false)
    {
        var response = await TryPublish(batch.Id, force);
        Assert.True(response.StatusCode == HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync());
        return await Finished(batch.Id);
    }

    /// <summary>Delivers, seals and publishes. Always with force, because one record of two is a lot.</summary>
    protected async Task<BatchResult> Import(Region region, IReadOnlyList<Delivered> records, string release = "2026-01-01.0", string source = "overture")
    {
        var batch = await Publish(await Seal(region, records, release, source), force: true);
        Assert.True(batch.Status == BatchStatus.Published, $"{batch.Failure} {Platform.Host.Log.All}");
        return batch.Result!;
    }

    /// <summary>The place of the current record, or null.</summary>
    protected async Task<Guid?> PlaceOf(string record)
    {
        var place = await Platform.Scalar<object>($"select place_id from catalog.record where external_id = '{record}' and superseded_revision is null");
        return place as Guid?;
    }

    protected async Task<PlaceProfile> Place(string record) => (await Get((await PlaceOf(record))!.Value)).Place!;

    protected async Task<ReviewInfo?> Review(string record) =>
        (await Get<ReviewList>("reviews?limit=200")).Items.SingleOrDefault(r => r.Record.ExternalId == record);

    protected Task<HttpResponseMessage> TryDecide(long review, string decision, Guid? placeId = null) =>
        Editor.PostAsJsonAsync($"/api/v1/reviews/{review}/decide", new { decision, placeId });

    protected async Task Decide(ReviewInfo? review, string decision, Guid? placeId = null)
    {
        Assert.NotNull(review);
        var response = await TryDecide(review.Id, decision, placeId);
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
    }
}
