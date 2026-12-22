using System.Net;
using System.Net.Http.Json;
using Gkp.Platform.Api;
using Npgsql;

namespace Gkp.Tests;

/// <summary>What happens around an import that is running, waiting or cut off.</summary>
public sealed class PublishingTests(Platform platform, DatabaseServer server) : DeliveryTests(platform)
{
    private const string Later = "2026-02-01.0";

    private static Delivered[] Some(Region region, int count, string phone = "+43 1 5550100") =>
        [.. Enumerable.Range(0, count).Select(i => new Delivered($"{region.Name}-{i}", Claims(region, $"Sample {i * 7919}", i * 40, phone: phone)))];

    [Fact]
    public async Task A_correction_waits_for_the_import_and_both_count()
    {
        var region = NewRegion();
        await Import(region, Some(region, 5));
        var place = await Place($"{region.Name}-0");
        var batch = await Seal(region, Some(region, 5, "+43 1 5550101"), Later);

        await using var blocker = await Database.OpenConnectionAsync();
        await using var hold = await Hold(blocker, "lock table catalog.place in exclusive mode");
        await TryPublish(batch.Id);
        await Until("select count(*) = 1 from pg_stat_activity where datname = current_database() and wait_event_type = 'Lock'");
        var correction = TryEdit(place.Id, place.Revision, [Entry("name", "Corrected")]);
        var stale = TryEdit((await PlaceOf($"{region.Name}-1"))!.Value, 1, [Entry("name", "Corrected")]);
        await Until("select count(*) = 3 from pg_stat_activity where datname = current_database() and wait_event_type = 'Lock'");
        // Reading does not wait.
        Assert.Equal("+43 1 5550100", (await Get(place.Id)).Place!.Phone);
        Assert.Equal(BatchStatus.Publishing, (await Get<BatchInfo>($"batches/{batch.Id}", Publisher)).Status);
        await hold.RollbackAsync();

        Assert.Equal(BatchStatus.Published, (await Finished(batch.Id)).Status);
        // The import changed the place in the meantime, so the person looks at it again.
        await Fails(await correction, HttpStatusCode.Conflict, "revision_changed");
        await Fails(await stale, HttpStatusCode.Conflict, "revision_changed");
        place = await Edit(await Place($"{region.Name}-0"), Entry("name", "Corrected"));
        Assert.Equal(("Corrected", "+43 1 5550101"), (place.Name, place.Phone));
    }

    [Fact]
    public async Task A_correction_before_the_import_is_seen_by_it()
    {
        var region = NewRegion();
        await Import(region, Some(region, 5));
        var place = await Place($"{region.Name}-0");
        var batch = await Seal(region, Some(region, 5, "+43 1 5550101"), Later);

        await using var blocker = await Database.OpenConnectionAsync();
        await using var hold = await Hold(blocker, "select pg_advisory_xact_lock(x'676B700001'::bigint)");
        var correction = TryEdit(place.Id, place.Revision, [Entry("phone", "+43 1 5550999")]);
        await Until("select count(*) = 1 from pg_locks where locktype = 'advisory' and not granted and database = (select oid from pg_database where datname = current_database())");
        await TryPublish(batch.Id);
        await Until("select count(*) = 2 from pg_locks where locktype = 'advisory' and not granted and database = (select oid from pg_database where datname = current_database())");
        await hold.RollbackAsync();

        Assert.Equal(HttpStatusCode.OK, (await correction).StatusCode);
        Assert.Equal(BatchStatus.Published, (await Finished(batch.Id)).Status);
        place = await Place($"{region.Name}-0");
        // The person did not know the new number.
        Assert.Equal(("+43 1 5550999", "phone"), (place.Phone, Assert.Single(place.Conflicts)));
    }

    [Fact]
    public async Task A_failed_import_leaves_nothing_and_says_so()
    {
        var region = NewRegion();
        var batch = await Seal(region, Some(region, 5));
        const string Revision = "select coalesce(max(id), 0) from catalog.revision";
        var revision = await Platform.Scalar<long>(Revision);
        await Run("""
            create function pg_temp_fail() returns trigger language plpgsql as $$ begin raise exception 'secret detail'; end $$;
            create trigger fail before insert on catalog.place for each statement execute function pg_temp_fail()
            """);
        try
        {
            batch = await Publish(batch);
        }
        finally
        {
            await Run("drop trigger fail on catalog.place; drop function pg_temp_fail()");
        }

        Assert.Equal((BatchStatus.Checked, null), (batch.Status, batch.PublishedRevision));
        Assert.DoesNotContain("secret", batch.Failure!);
        Assert.Contains("secret detail", Platform.Host.Log.All);
        Assert.Equal(revision, await Platform.Scalar<long>(Revision));
        Assert.Equal(0L, await Platform.Scalar<long>($"select count(*) from catalog.record where region = '{region.Name}'"));
        batch = await Publish(batch);
        Assert.Equal((BatchStatus.Published, null), (batch.Status, batch.Failure));
    }

    [Fact]
    public async Task Queued_imports_run_one_after_the_other()
    {
        var region = NewRegion();
        var first = await Seal(region, Some(region, 5));
        var second = await Seal(region, Some(region, 5, "+43 1 5550101"), Later);
        await using var blocker = await Database.OpenConnectionAsync();
        await using var hold = await Hold(blocker, "select pg_advisory_xact_lock(x'676B700001'::bigint)");
        await TryPublish(first.Id);
        await TryPublish(second.Id);
        await Fails(await TryPublish(first.Id), HttpStatusCode.Conflict, "conflict");
        await hold.RollbackAsync();
        (first, second) = (await Finished(first.Id), await Finished(second.Id));
        Assert.True(first.PublishedRevision < second.PublishedRevision);
        Assert.Equal((5, 5), (first.Result!.Created, second.Result!.Changed));
    }

    [Fact]
    public async Task Checking_the_references_of_a_large_import_may_take_its_time()
    {
        var name = DatabaseServer.NewName();
        await server.Create(name);
        await using var host = new PlatformHost(server.Name(name) + ";Command Timeout=2");
        Assert.Equal(HttpStatusCode.OK, (await host.WaitUntilReady()).StatusCode);
        await using var database = NpgsqlDataSource.Create(server.Name(name));
        // Stands for the checks of a million rows, which run at the same moment.
        await Scalar<object>(database, """
            create function slow() returns trigger language plpgsql as $$ begin perform pg_sleep(3); return null; end $$;
            create constraint trigger slow after insert on catalog.place deferrable initially deferred for each row execute function slow();
            select 1
            """);
        var region = NewRegion();
        var delivery = await Deliver(database, region.Name, region.Area, Some(region, 1));
        using var publisher = host.User("publish");
        var batch = await Read<BatchInfo>(await publisher.PostAsync($"/api/v1/intake/{delivery}/seal", null));
        await publisher.PostAsJsonAsync($"/api/v1/batches/{batch.Id}/publish", new { });
        batch = await Finished(batch.Id, publisher);
        Assert.Equal((BatchStatus.Published, null), (batch.Status, batch.Failure));
    }

    [Fact]
    public async Task The_next_start_takes_up_an_import_that_was_cut_off()
    {
        var name = DatabaseServer.NewName();
        await server.Create(name);
        await using var database = NpgsqlDataSource.Create(server.Name(name));
        var region = NewRegion();
        long batch;
        await using (var host = new PlatformHost(server.Name(name)))
        {
            Assert.Equal(HttpStatusCode.OK, (await host.WaitUntilReady()).StatusCode);
            using var publisher = host.User("publish");
            var delivery = await Deliver(database, region.Name, region.Area, Some(region, 50));
            batch = (await Read<BatchInfo>(await publisher.PostAsync($"/api/v1/intake/{delivery}/seal", null))).Id;

            // Everything is written except the places, then the connection is gone: the same host tries again.
            await using var blocker = await database.OpenConnectionAsync();
            await using var hold = await Hold(blocker, "lock table catalog.place in exclusive mode");
            await publisher.PostAsJsonAsync($"/api/v1/batches/{batch}/publish", new { });
            await Until(Waiting, database);
            Assert.True(await Scalar<bool>(database, "select bool_and(pg_terminate_backend(pid)) from pg_stat_activity where datname = current_database() and wait_event_type = 'Lock'"));
            await Until(Waiting, database);

            // And now the service itself ends.
        }

        Assert.Equal("publishing 0", await Scalar<string>(database, "select b.status || ' ' || (select count(*) from catalog.record) from catalog.batch b"));
        await using var next = new PlatformHost(server.Name(name));
        Assert.Equal(HttpStatusCode.OK, (await next.WaitUntilReady()).StatusCode);
        var info = await Finished(batch, next.User("publish"));
        Assert.Equal((BatchStatus.Published, 50, "Test Editor"), (info.Status, info.Result!.Created, info.DecidedBy));
        Assert.Equal(1L, await Scalar<long>(database, "select count(*) from catalog.revision"));
        Assert.Equal(50L, await Scalar<long>(database, "select count(*) from catalog.place"));
    }

    private const string Waiting = "select count(*) = 1 from pg_stat_activity where datname = current_database() and wait_event_type = 'Lock'";

    private static async Task<NpgsqlTransaction> Hold(NpgsqlConnection connection, string statement)
    {
        var transaction = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand(statement, connection);
        await command.ExecuteNonQueryAsync();
        return transaction;
    }

    private Task Run(string sql) => Scalar<object>(Database, sql + "; select 1");

    private static async Task<T> Scalar<T>(NpgsqlDataSource database, string sql)
    {
        await using var command = database.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    private Task Until(string condition) => Until(condition, Database);

    private static async Task Until(string condition, NpgsqlDataSource database)
    {
        for (var attempt = 0; attempt < 600; attempt++)
        {
            if (await Scalar<bool>(database, condition))
            {
                return;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException(condition);
    }
}
