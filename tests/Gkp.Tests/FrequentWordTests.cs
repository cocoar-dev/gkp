using Gkp.Platform.Api;
using Npgsql;

namespace Gkp.Tests;

/// <summary>Words that more places have in their name than the search can read.</summary>
public sealed class FrequentWordTests(DatabaseServer server) : IAsyncLifetime
{
    private PlatformHost _host = null!;
    private HttpClient _reader = null!;

    public async ValueTask InitializeAsync()
    {
        var name = DatabaseServer.NewName();
        await server.Create(name);
        _host = new(server.Name(name));
        await _host.WaitUntilReady();
        _reader = _host.User("read");
        await using var database = NpgsqlDataSource.Create(server.Name(name));
        // Nobody knows most of them. A few hundred are known, and one is known best.
        await using var fill = database.CreateCommand("""
            insert into catalog.revision (actor, action) values ('test', 'import');
            insert into catalog.place (id, created_revision, revision, name, category, position, facts, search_keys, search_text, prominence)
            select gen_random_uuid(), 1, 1, name, category, st_point(lon, lat, 4326), jsonb_build_object(
                'name', jsonb_build_object('state', 'known', 'value', name), 'category', jsonb_build_object('state', 'known', 'value', category),
                'position', jsonb_build_object('state', 'known', 'value', jsonb_build_object('lat', lat, 'lon', lon))), array[lower(name)], lower(name), prominence from (
              select 'Beispielhaus ' || nr, 'other', 10 + nr * 0.0005, 50.0, case when nr <= 400 then 0.3 else 0 end from generate_series(1, 6000) nr
              union all select 'Haus der Beispiele', 'museum', 16.37, 48.2, 0.8
              union all select 'Haus', 'district', 16.38, 48.21, 0
              union all select 'Haus am Rand', 'store', 9.0, 47.0, 0
              union all select 'Museum ' || nr, 'other', 12 + nr * 0.0005, 51.0, 0 from generate_series(1, 6000) nr
              union all select 'Alte Sammlung ' || nr, 'museum', 14.0, 47.0 + nr * 0.001, 0.2 from generate_series(1, 120) nr
            ) p(name, category, lon, lat, prominence);
            analyze catalog.place;
            """);
        await fill.ExecuteNonQueryAsync();
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private async Task<SearchAnswer> Search(string query)
    {
        var answer = await _reader.GetAsync($"/api/v1/places?{query}");
        Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync());
        return (await answer.Content.ReadFromJsonAsync<SearchAnswer>(PlatformTests.Json))!;
    }

    [Fact]
    public async Task Find_the_best_known_places_and_the_district()
    {
        var answer = await Search("q=haus&limit=5");
        Assert.True(answer.Truncated);
        Assert.Equal(["Haus", "Haus der Beispiele"], answer.Items.Take(2).Select(p => p.Name).Order());
    }

    [Fact]
    public async Task Find_all_places_of_a_small_area()
    {
        var answer = await Search("q=haus&bbox=8.99,46.99,9.01,47.01");
        Assert.Equal("Haus am Rand", Assert.Single(answer.Items).Name);
        answer = await Search("q=haus&lat=47&lon=9&limit=200");
        Assert.Contains("Haus am Rand", answer.Items.Select(p => p.Name));
    }

    [Fact]
    public async Task Find_the_few_places_of_a_large_area() =>
        Assert.Equal("Haus am Rand", Assert.Single((await Search("q=haus&bbox=8,46,9.5,48")).Items).Name);

    [Fact]
    public async Task Find_the_places_of_the_kind_they_name()
    {
        var names = (await Search("q=museum&limit=100")).Items.Select(p => p.Name).ToArray();
        Assert.Equal("Haus der Beispiele", names[0]);
        Assert.Contains(names, name => name.StartsWith("Alte Sammlung", StringComparison.Ordinal));
    }
}
