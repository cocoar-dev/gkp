using System.Text.Json;
using Gkp.Engine;

namespace Gkp.Tests;

/// <summary>The way through the native interface. The rules themselves are tested in Rust.</summary>
public sealed class EngineTests
{
    private readonly CatalogEngine _engine = new();

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public void Gives_the_keys_of_every_text() =>
        Assert.Equal(["schonbrunn", "schoenbrunn", "zoo"], _engine.Keys("Schönbrunn", "Zoo"));

    [Fact]
    public void Matches_a_record_with_a_candidate()
    {
        var here = new GeoPosition(48.2108, 16.3651);
        var decision = _engine.Match([new(
            new() { Name = "Café Central", Position = here },
            [new() { Id = "a", Name = "Cafe Central Wien", Position = here }])])[0];
        Assert.Equal((MatchOutcome.Same, "a"), (decision.Outcome, decision.Id));
        Assert.Equal(1.0, decision.Evidence[0].Name, 0.1);
    }

    [Fact]
    public void Resolves_an_entry_against_a_record()
    {
        var policy = new SourcePolicy(["sample"], new Dictionary<string, IReadOnlyList<string>>(), new Dictionary<string, double>(), []);
        var entry = new EntryClaim("e", "name", Json("\"Right\""), false, null, new Dictionary<string, IReadOnlyList<JsonElement>>(), 0);
        var record = new RecordClaims("r", "sample", new Dictionary<string, JsonElement> { ["name"] = Json("\"Wrong\"") }, 0.5, 0);
        var request = new ResolveRequest(EngineTime.Format(DateTimeOffset.UnixEpoch), policy, [new("p", [entry], [record])]);
        var fact = _engine.Resolve(request)[0].Facts["name"];
        Assert.Equal((FactState.Conflicting, "e"), (fact.State, fact.Origin.Entry));
        Assert.Equal("r", Assert.Single(fact.Alternatives!).Origin.Record);
    }

    [Fact]
    public void Evaluates_opening_hours()
    {
        var schedule = Json("""{"weekly":[{"days":["tu"],"intervals":[{"from":"10:00","until":"18:00","lastAdmission":"17:15"}]}]}""");
        var day = Assert.Single(_engine.Hours(new(schedule, "2026-12-22", "2026-12-22", null)).Days);
        Assert.Equal(("open", "17:15"), (day.Status, day.Intervals[0].LastAdmission));
    }

    [Fact]
    public void Judges_many_places_at_a_moment()
    {
        var schedule = Json("""{"weekly":[{"days":["tu"],"intervals":[{"from":"20:00","until":"02:00"}]},{"days":["we"],"intervals":[]}]}""");
        Assert.Equal(
            [new("open", "2026-12-16T02:00"), new("unknown", null), new("closed", null)],
            _engine.Openings([
                new(schedule, "2026-12-16T01:00", new([], [])), new(Json("{}"), "2026-12-16T01:00", null),
                new(schedule, "2026-12-16T01:00", null, "permanently_closed")]));
    }

    [Fact]
    public void Says_what_is_wrong_with_a_request() =>
        Assert.Contains("no time", Assert.Throws<InvalidEngineRequestException>(() =>
            _engine.Hours(new(Json("""{"weekly":[{"days":["mo"],"intervals":[{"from":"9","until":"18:00"}]}]}"""), "2026-12-22", "2026-12-22", null))).Message);

    [Fact]
    public void Serves_parallel_calls() =>
        Parallel.For(0, 2_000, i => Assert.Equal([$"cafe {i}"], _engine.Keys($"Café {i}")));
}
