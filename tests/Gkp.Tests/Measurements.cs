using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Gkp.Platform.Search;

namespace Gkp.Tests;

/// <summary>
/// How long a large import and the search on its result take. Runs only when asked for:
/// <c>dotnet test --project tests/Gkp.Tests -c Release -- --explicit only --show-live-output on</c>
/// </summary>
public sealed class Measurements(Platform platform, ITestOutputHelper output) : PlatformTests(platform)
{
    private const int Places = 120_000;
    private const int Rounds = 40;

    // Invented names from common words, with the spread of a large city: many short lists of similar names.
    private const string Fill = """
        with words as (
          select array['Schloss','Haus','Garten','Markt','Kirche','Stern','Sonne','Berg','Tal','Wald','Brunnen','Linde','Adler','Löwe','Rose',
              'Mühle','Brücke','Turm','Hof','Park','Quelle','Wiese','Krone','Anker','Falke','Birke','Eiche','Nord','Süd','Mond'] as first,
            array['Café','Restaurant','Hotel','Museum','Galerie','Apotheke','Bäckerei','Bar','Studio','Praxis','Friseur','Buchhandlung','Pizzeria','Bistro',
              'Pension','Theater','Atelier','Werkstatt','Boutique','Bank'] as kind,
            array['restaurant','restaurant','cafe','store','store','store','business','business','business','business','health','health','bar','hotel',
              'museum','other','supermarket','parking','fast_food','place_of_worship'] as category),
        item as (
          select n, w.*, 48.2 + 0.05 * sqrt(-2 * ln(random() + 1e-9)) * cos(2 * pi() * random()) as lat,
            16.37 + 0.08 * sqrt(-2 * ln(random() + 1e-9)) * cos(2 * pi() * random()) as lon,
            floor(random() * 30)::int + 1 as a, floor(random() * 30)::int + 1 as b, floor(random() * 20)::int + 1 as k, floor(random() * 20)::int + 1 as c
          from generate_series(1, $1) n, words w)
        insert into catalog.record (source_key, external_id, region, place_id, claims, confidence, content_hash, batch_id, link_kind, link_revision)
        select $2, 'x' || n, 'large', ('00000000-0000-7000-8000-' || lpad(to_hex(n), 12, '0'))::uuid, jsonb_build_object(
            'name', kind[k] || ' ' || first[a] || lower(first[b]) || case when n % 3 = 0 then ' ' || n % 997 else '' end,
            'category', category[c],
            'position', jsonb_build_object('lat', lat, 'lon', lon),
            'address', jsonb_build_object('street', first[b] || 'gasse ' || n % 150, 'postcode', (1010 + 10 * (n % 23))::text, 'locality', 'Musterstadt', 'country', 'AT'),
            'phone', '+43 1 555' || lpad(n::text, 7, '0'), 'website', 'https://place' || n || '.example',
            'operating_status', case when n % 50 = 0 then 'permanently_closed' else 'operational' end,
            'source_category', jsonb_build_array('synthetic', category[c]))
            -- Few places have known hours.
            || case when n % 50 = 1 then jsonb_build_object('opening_hours', jsonb_build_object('weekly', jsonb_build_array(jsonb_build_object(
              'days', '["mo","tu","we","th","fr","sa","su"]'::jsonb,
              'intervals', jsonb_build_array(jsonb_build_object('from', lpad((8 + n % 12)::text, 2, '0') || ':00', 'until', '23:00')))))) else '{}' end,
          0.3 + 0.7 * random(), '', $3, 'created', $4
        from item
        """;

    /// <summary>Resolving everything once more is one of the measurements.</summary>
    public override ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact(Explicit = true)]
    public async Task Large_import_and_search()
    {
        await Platform.Import("overture", "large", Vienna);
        await Platform.Import("osm", "large", Vienna);
        var batches = (await Platform.Scalar<long[]>("select array_agg(id order by source_key desc) from catalog.batch"));

        await Import("120,000 new places", "overture", batches[0]);
        await Import("a second source for all of them", "osm", batches[1]);
        await Resolve("again, nothing changed", 0, _ => Task.CompletedTask);
        await Resolve("new claims for a tenth", Places / 10, change => change.Connection.Execute(
            "update catalog.record set claims = claims || '{\"phone\": \"+43 1 9999999\"}' where source_key = 'overture' and id % 10 = 0", default));

        var random = new Random(1);
        string Near() => string.Create(CultureInfo.InvariantCulture, $"lat={48.2 + (random.NextDouble() * 0.06) - 0.03:F5}&lon={16.37 + (random.NextDouble() * 0.1) - 0.05:F5}");
        string[] names = ["sonnenberg", "Löwebrunnen", "loewebrunnen", "Museum Mondtal", "cafe rosewald", "Hotel Kronelinde", "Buchhandlung Ankerturm", "Falkebirke 12"];
        string Name() => Uri.EscapeDataString(names[random.Next(names.Length)]);
        await Search("name", () => $"q={Name()}");
        await Search("name with typing error", () => $"q={Uri.EscapeDataString(names[random.Next(names.Length)].Remove(4, 1))}");
        await Search("name near a point", () => $"q={Name()}&{Near()}");
        await Search("name in the box of the whole city", () => $"q={Name()}&bbox=16.1,48.0,16.7,48.4");
        await Search("frequent word near a point", () => $"q=restaurant&{Near()}");
        await Search("frequent word, no area", () => "q=hotel");
        await Search("two letters", () => $"q={(char)('a' + random.Next(20))}a");
        await Search("around a point, 1 km", () => $"{Near()}&radius=1000");
        await Search("around a point, 5 km", () => $"{Near()}&radius=5000");
        await Search("museums within 5 km", () => $"{Near()}&radius=5000&category=museum");
        await Search("around a point, 1 km, open at a moment", () => $"{Near()}&radius=1000&at=2026-07-14T18:00&opening=open");
        await Search("around a point, 5 km, open at a moment", () => $"{Near()}&radius=5000&at=2026-07-14T18:00&opening=open");
        await Search("frequent word near a point, open at a moment", () => $"q=restaurant&{Near()}&at=2026-07-14T18:00&opening=open");
        await Search("box of a district", () => "bbox=16.35,48.19,16.38,48.21");
        await Search("box of the whole city", () => "bbox=16.1,48.0,16.7,48.4");

        var watch = Stopwatch.StartNew();
        await Get<QualityAnswer>("quality");
        output.WriteLine($"quality: {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        var place = await Create("One more");
        await Edit(place, Entry("name", "One more edited"));
        output.WriteLine($"create and edit one place: {watch.ElapsedMilliseconds} ms");
    }

    private Task Import(string what, string source, long batch) => Resolve(what, Places, change =>
        change.Connection.Execute(Fill, default, Places, source, batch, change.Revision));

    private async Task Resolve(string what, int expected, Func<CatalogChange, Task> prepare)
    {
        var ids = Enumerable.Range(1, Places).Select(n => Guid.Parse($"00000000-0000-7000-8000-{n:x12}")).ToArray();
        GC.Collect();
        using var process = Process.GetCurrentProcess();
        long peak = 0;
        using var sampling = new Timer(_ => { process.Refresh(); peak = Math.Max(peak, process.WorkingSet64); }, null, 0, 50);
        var before = process.WorkingSet64;
        var allocated = GC.GetTotalAllocatedBytes();
        await Platform.Service<CatalogWriter>().Write(new("test", "measure"), async change =>
        {
            await prepare(change);
            var watch = Stopwatch.StartNew();
            change.Affect(ids);
            var changed = await change.Resolve();
            output.WriteLine($"{what}: {watch.Elapsed.TotalSeconds:F1} s, {changed} changed, working set {before >> 20} MB before and at most {peak >> 20} MB, "
                + $"{(GC.GetTotalAllocatedBytes() - allocated) >> 20} MB allocated");
            Assert.Equal(expected, changed);
            return true;
        }, default, wait: true);
    }

    private async Task Search(string what, Func<string> query)
    {
        var times = new List<double>();
        var found = 0;
        for (var i = 0; i < Rounds + 5; i++)
        {
            var path = $"/api/v1/places?{query()}";
            var start = Stopwatch.GetTimestamp();
            var answer = await Reader.GetFromJsonAsync<SearchAnswer>(path, Json);
            if (i >= 5)
            {
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                found += answer!.Items.Count;
            }
        }

        times.Sort();
        output.WriteLine($"search, {what}: p50 {times[Rounds / 2]:F0} ms, p95 {times[Rounds * 95 / 100]:F0} ms, {found / (double)Rounds:F0} of at most {PlaceSearch.DefaultLimit} places");
    }
}
