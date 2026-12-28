namespace Gkp.Import.Tests;

public sealed class OvertureTests
{
    [Fact]
    public void Everything_a_place_says_becomes_a_claim()
    {
        var file = Files.Write("""
            ('full', 10.1234567, 50.7654321, 0.75,
             ['', 'example.org', 'https://example.org/museum'], ['nobody', 'info@example.org'], ['+4312345'],
             [{'freeform': 'Hauptstraße  1', 'locality': 'Musterstadt', 'postcode': '1234', 'region': 'XX-1', 'country': 'at'}],
             {'primary': ' Museum ', 'common': map {'en': 'The Museum', 'de': 'Museum'}, 'rules': [{'variant': 'short', 'value': 'MUS'}]},
             [{'property': '', 'dataset': 'meta', 'license': 'CDLA-Permissive-2.0', 'record_id': '1'},
              {'property': '/properties/confidence', 'dataset': 'meta', 'license': 'CDLA-Permissive-2.0', 'record_id': '2'},
              {'property': '', 'dataset': 'AllThePlaces', 'license': 'CC0-1.0', 'record_id': '3'}],
             'open', {'primary': 'museum', 'hierarchy': ['arts_and_entertainment', 'museum'], 'alternates': null})
            """);

        var (records, _) = Read(file);

        var record = Assert.Single(records);
        Assert.Equal("full", record.ExternalId);
        Assert.Equal(0.75, record.Confidence);
        var claims = record.Claims;
        Assert.Equal("Museum", claims.Name);
        Assert.Equal(["MUS", "The Museum"], claims.Aliases);
        Assert.Equal(["arts_and_entertainment", "museum"], claims.SourceCategory);
        Assert.Equal(new Position(50.7654321, 10.1234567), claims.Position);
        Assert.Equal(new Address("Hauptstraße 1", "1234", "Musterstadt", "XX-1", "AT"), claims.Address);
        Assert.Equal("https://example.org/museum", claims.Website);
        Assert.Equal("info@example.org", claims.Email);
        Assert.Equal("+4312345", claims.Phone);
        Assert.Equal("operational", claims.OperatingStatus);
        Assert.Equal([new("AllThePlaces", "CC0-1.0"), new("meta", "CDLA-Permissive-2.0")], claims.SourceDatasets);
    }

    [Theory]
    [InlineData("\"Musterstadt, Gb\"", null)]
    [InlineData("MUSTERSTADT, UK", null)]
    [InlineData("-", null)]
    [InlineData("Musterstadt 5", "Musterstadt 5")]
    [InlineData("Neue Straße, Musterstadt", "Neue Straße, Musterstadt")]
    public void A_town_is_no_street(string street, string? expected) =>
        Assert.Equal(new Address(expected, "MU1 2ST", "Musterstadt", null, "GB"), Cleaning.Address(street, "MU1 2ST", "Musterstadt", null, "gb"));

    [Fact]
    public void What_a_place_does_not_say_stays_unknown()
    {
        var (records, _) = Read(Files.Write(Files.Named("bare", 10.5, 50.5, "Bare")));

        var claims = Assert.Single(records).Claims;
        Assert.Null(claims.OperatingStatus);
        Assert.Null(claims.SourceCategory);
        Assert.Null(claims.Address);
        Assert.Null(claims.Website);
        Assert.Null(claims.Aliases);
    }

    [Fact]
    public void Only_places_of_the_area_with_a_usable_name_are_read()
    {
        var file = Files.Write(string.Join(",\n",
            Files.Named("inside", 10.5, 50.5, "Inside"),
            Files.Named("edge", 11, 51, "Edge"),
            Files.Named("outside", 11.5, 50.5, "Outside"),
            Files.Named("nameless", 10.5, 50.5, "  "),
            Files.Named("endless", 10.5, 50.5, new string('x', 201))));

        var (records, report) = Read(file);

        Assert.Equal(["edge", "inside"], records.Select(record => record.ExternalId).Order());
        Assert.Equal(["0 businesses left out, 2 skipped without a usable name"], report);
    }

    [Theory]
    [InlineData("'services_and_business', 'legal_service', 'notary_public'", false)]
    [InlineData("'services_and_business', 'new_kind'", false)]
    [InlineData("'services_and_business', 'financial_service', 'bank_or_credit_union'", true)]
    [InlineData("'services_and_business', 'shipping_or_delivery_service', 'post_office'", true)]
    [InlineData("'new_kind'", true)]
    [InlineData("'food_and_drink', 'pub'", true)]
    public void Businesses_that_nobody_visits_are_left_out(string kinds, bool kept)
    {
        var file = Files.Write(Files.Named("kind", 10.5, 50.5, "Example").Replace(
            "null, null)", $"null, {{'primary': null, 'hierarchy': [{kinds}], 'alternates': null}})", StringComparison.Ordinal));

        var (records, report) = Read(file);

        Assert.Equal(kept ? 1 : 0, records.Count);
        Assert.Equal([$"{(kept ? 0 : 1)} businesses left out, 0 skipped without a usable name"], report);
    }

    private static (List<SourceRecord> Records, IEnumerable<string> Report) Read(string file)
    {
        try
        {
            using var places = OvertureRelease.Open(file, "2026-01-31.0", new Area(Files.Area));
            return (places.Read().ToList(), places.Report().ToList());
        }
        finally
        {
            File.Delete(file);
        }
    }
}
