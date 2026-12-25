using Npgsql;

namespace Gkp.Import.Tests;

public sealed class IntakeTests(Database database) : IClassFixture<Database>
{
    private static readonly DateTimeOffset RetrievedAt = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_delivery_arrives_complete()
    {
        var file = Files.Write(string.Join(",\n", Files.Named("a", 10.5, 50.5, "A"), Files.Named("b", 10.6, 50.6, "B")));
        using var places = OvertureRelease.Open(file, "2026-01-31.0", new Area(Files.Area));
        File.Delete(file);

        var (batch, records) = await Intake.DeliverAsync(database.Importer, Delivery("complete"), places.Read());

        Assert.Equal(2, records);
        Assert.Equal(
            "overture 2026-01-31.0 BOX(10 50,11 51) 2 true true",
            await database.ReadAsync<string>($"""
                select concat_ws(' ', source_key, release, box2d(area), record_count,
                  (completed_at is not null)::text, (retrieved_at = '2026-01-31T12:00Z')::text)
                from intake.batch where id = {batch} and region = 'complete'
                """));
        Assert.Equal(
            """{"name": "A", "position": {"lat": 50.5, "lon": 10.5}, "source_datasets": [{"dataset": "meta", "license": "CDLA-Permissive-2.0"}]}""",
            await database.ReadAsync<string>($"select claims::text from intake.record where batch_id = {batch} and external_id = 'a'"));
    }

    [Fact]
    public async Task A_delivery_says_which_land_it_covers()
    {
        var delivery = Delivery("border") with { Area = Area.Parse(AreaTests.Triangle) };

        await Intake.DeliverAsync(database.Importer, delivery, [Record("a")]);

        Assert.Equal(
            "true true false",
            await database.ReadAsync<string>("""
                select concat_ws(' ', st_isvalid(area)::text, st_covers(area, 'srid=4326;point(10.2 50.2)')::text,
                  st_covers(area, 'srid=4326;point(10.8 50.8)')::text)
                from intake.batch where region = 'border'
                """));
    }

    [Fact]
    public async Task An_aborted_delivery_leaves_nothing()
    {
        static IEnumerable<SourceRecord> Broken()
        {
            for (var i = 0; i < 50_000; i++)
            {
                yield return Record($"{i}");
            }

            throw new IOException("The source broke off.");
        }

        await Assert.ThrowsAsync<IOException>(() => Intake.DeliverAsync(database.Importer, Delivery("aborted"), Broken()));

        Assert.Equal(0, await database.ReadAsync<long>("select count(*) from intake.batch where region = 'aborted'"));
        Assert.Equal(0, await database.ReadAsync<long>("select count(*) from intake.record r where not exists (select from intake.batch b where b.id = r.batch_id)"));
    }

    [Fact]
    public async Task An_empty_delivery_is_refused()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => Intake.DeliverAsync(database.Importer, Delivery("empty"), []));

        Assert.Equal(0, await database.ReadAsync<long>("select count(*) from intake.batch where region = 'empty'"));
    }

    [Theory]
    [InlineData("select count(*) from catalog.place")]
    [InlineData("insert into catalog.revision (actor, action) values ('importer', 'test')")]
    [InlineData("update catalog.source set license = 'none'")]
    [InlineData("truncate catalog.batch cascade")]
    [InlineData("create table catalog.other (id int)")]
    [InlineData("create table intake.other (id int)")]
    [InlineData("update intake.record set claims = '{}'")]
    [InlineData("delete from intake.batch")]
    public async Task The_role_of_the_importer_can_do_nothing_else(string sql)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(() => Database.ExecuteAsync(database.Importer, sql));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    private static Delivery Delivery(string region) => new("overture", "2026-01-31.0", region, new Area(Files.Area), RetrievedAt);

    private static SourceRecord Record(string id) =>
        new(id, new Claims { Name = id, Position = new Position(50.5, 10.5), SourceDatasets = [new("meta", "CDLA-Permissive-2.0")] }, 0.5);
}
