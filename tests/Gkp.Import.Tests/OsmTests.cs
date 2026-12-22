namespace Gkp.Import.Tests;

public sealed class OsmTests
{
    [Fact]
    public void Everything_a_place_says_becomes_a_claim()
    {
        var (records, _) = Read(Node(7, """
            "name": " Schloss  Muster ", "name:de": "Schloss Muster", "name:en": "Muster Palace", "int_name": "Muster Palace",
            "alt_name": "Altes Schloss;Musterburg", "short_name": "SM", "official_name": "Bundesschloss Muster", "name:fr": "Château",
            "historic": "castle", "tourism": "attraction", "addr:street": "Hauptstraße", "addr:housenumber": "1a", "addr:postcode": "1234",
            "addr:city": "Musterstadt", "addr:country": "at", "contact:website": "example.org;https://example.org/schloss",
            "phone": "+43 1 234;+43 1 235", "email": "info@example.org", "opening_hours": "Tu-Su 10:00-17:00; PH off",
            "wikidata": "Q1", "wikipedia": "de:Schloss Muster"
            """));

        var record = Assert.Single(records);
        Assert.Equal("node/7", record.ExternalId);
        Assert.Null(record.Confidence);
        var claims = record.Claims;
        Assert.Equal("Schloss Muster", claims.Name);
        Assert.Equal(["Altes Schloss", "Bundesschloss Muster", "Muster Palace", "Musterburg", "SM"], claims.Aliases);
        Assert.Equal(["historic", "historic=castle"], claims.SourceCategory);
        Assert.Equal(new Position(50.5, 10.5), claims.Position);
        Assert.Equal(new Address("Hauptstraße 1a", "1234", "Musterstadt", null, "AT"), claims.Address);
        Assert.Equal("https://example.org/schloss", claims.Website);
        Assert.Equal("+43 1 234", claims.Phone);
        Assert.Equal("info@example.org", claims.Email);
        Assert.Equal("closed", claims.OpeningHours!.PublicHolidays);
        Assert.Equal("Q1", claims.SourceWikidata);
        Assert.Equal("de:Schloss Muster", claims.SourceWikipedia);
        Assert.Equal([new("OpenStreetMap", "ODbL-1.0")], claims.SourceDatasets);
    }

    [Theory]
    [InlineData("en:Muster Gardens", "Muster Gardens")]
    [InlineData("de:Urania (Musterstadt)", "Urania")]
    [InlineData("de:Muster_Garten", "Muster Garten")]
    [InlineData("de:Royal Muster Gardens", null)]
    [InlineData("en:Muster Hill#History", null)]
    [InlineData("de:Liste der Gärten in Musterstadt", null)]
    [InlineData("https://en.wikipedia.org/wiki/Muster_Gardens", null)]
    public void The_title_of_its_article_is_a_name_too(string article, string? alias)
    {
        var tags = $""" "name": "Royal Muster Gardens", "leisure": "garden", "wikipedia": "{article}" """;

        Assert.Equal(alias is null ? null : [alias], Assert.Single(Read(Node(1, tags)).Records).Claims.Aliases);
        // An article about several objects is about something else, such as the street they are in.
        Assert.All(Read(string.Join(",\n", Node(1, tags), Node(2, tags))).Records, record => Assert.Null(record.Claims.Aliases));
    }

    [Fact]
    public void What_a_place_does_not_say_stays_unknown()
    {
        var claims = Assert.Single(Read(Node(1, """ "name": "Bare", "amenity": "cafe" """)).Records).Claims;

        Assert.Null(claims.Aliases);
        Assert.Null(claims.Address);
        Assert.Null(claims.Website);
        Assert.Null(claims.OpeningHours);
        Assert.Null(claims.OperatingStatus);
    }

    [Theory]
    // The first in the list says best what it is.
    [InlineData(""" "amenity": "place_of_worship", "tourism": "attraction" """, "amenity amenity=place_of_worship")]
    [InlineData(""" "amenity": "arts_centre", "tourism": "museum" """, "tourism tourism=museum")]
    [InlineData(""" "amenity": "restaurant", "historic": "building" """, "amenity amenity=restaurant")]
    [InlineData(""" "shop": "car;books" """, "shop shop=books")]
    [InlineData(""" "railway": "station", "public_transport": "station" """, "railway railway=station")]
    [InlineData(""" "aeroway": "terminal", "building": "yes" """, "aeroway aeroway=terminal")]
    // What kind of memorial it is decides.
    [InlineData(""" "historic": "memorial" """, "historic historic=memorial")]
    [InlineData(""" "historic": "memorial", "memorial": "statue" """, "historic historic=memorial memorial=statue")]
    [InlineData(""" "historic": "memorial", "memorial": "plaque" """, null)]
    [InlineData(""" "tourism": "information", "information": "office" """, "tourism tourism=information information=office")]
    [InlineData(""" "tourism": "information", "information": "guidepost" """, null)]
    [InlineData(""" "tourism": "information" """, null)]
    // Only what is listed.
    [InlineData(""" "shop": "vacant" """, null)]
    [InlineData(""" "amenity": "bench" """, null)]
    [InlineData(""" "highway": "residential" """, null)]
    [InlineData(""" "highway": "pedestrian" """, null)]
    [InlineData(""" "highway": "pedestrian", "area": "yes" """, "highway highway=pedestrian")]
    // Nobody can visit it, or not any more, or not yet.
    [InlineData(""" "leisure": "garden", "access": "private" """, null)]
    [InlineData(""" "leisure": "garden", "access": "customers" """, "leisure leisure=garden")]
    [InlineData(""" "disused:amenity": "pub" """, null)]
    [InlineData(""" "tourism": "attraction", "abandoned": "yes" """, null)]
    [InlineData(""" "tourism": "attraction", "abandoned": "no" """, "tourism tourism=attraction")]
    // What it was before, or will be.
    [InlineData(""" "amenity": "cafe", "disused:amenity": "pub" """, "amenity amenity=cafe")]
    [InlineData(""" "tourism": "museum", "construction:shop": "gift" """, "tourism tourism=museum")]
    public void Only_listed_places_somebody_can_visit_are_read(string tags, string? category)
    {
        var (records, _) = Read(Node(1, $""" "name": "Place", {tags} """));

        Assert.Equal(category, records.Select(record => string.Join(' ', record.Claims.SourceCategory!)).SingleOrDefault());
    }

    [Theory]
    [InlineData(null, null, "High Street 5")]
    [InlineData("AT", null, "High Street 5")]
    [InlineData("GB", null, "5 High Street")]
    [InlineData("GB", "AT", "High Street 5")]
    public void An_address_is_written_as_in_its_country(string? region, string? country, string street)
    {
        var tags = country is null ? "" : $""", "addr:country": "{country}" """;
        using var places = OsmFiles.Load(
            Node(1, $""" "name": "A", "amenity": "cafe", "addr:street": "High Street", "addr:housenumber": "5"{tags} """), region);

        Assert.Equal(new Address(street, null, null, null, country), Assert.Single(places.Read()).Claims.Address);
    }

    [Fact]
    public void Only_places_of_the_area_with_a_usable_name_are_read()
    {
        var (records, report) = Read(string.Join(",\n",
            Node(1, """ "name": "Inside", "amenity": "cafe" """),
            Node(2, """ "name": "Edge", "amenity": "cafe" """, 51, 11),
            Node(3, """ "name": "Outside", "amenity": "cafe" """, 50.5, 11.5),
            Node(4, """ "amenity": "cafe" """),
            Node(5, """ "name": "  ", "amenity": "cafe" """)));

        Assert.Equal(["node/1", "node/2"], records.Select(record => record.ExternalId).Order());
        Assert.Contains("1 skipped without a usable name, 0 without a position", report);
    }

    [Fact]
    public void Opening_hours_that_are_not_understood_are_left_out_and_counted()
    {
        var (records, report) = Read(string.Join(",\n",
            Node(1, """ "name": "A", "amenity": "cafe", "opening_hours": "Mo-Fr 09:00-17:00" """),
            Node(2, """ "name": "B", "amenity": "cafe", "opening_hours": "Mo-Fr 09:00+" """),
            Node(3, """ "name": "C", "amenity": "cafe", "opening_hours": "Mo-Sa 10:00+" """),
            Node(4, """ "name": "D", "amenity": "cafe" """)));

        Assert.Equal(["node/1"], records.Where(record => record.Claims.OpeningHours is not null).Select(record => record.ExternalId));
        Assert.Equal(["3 with opening hours, 1 of them understood", "  not understood: 2 open end"], report[1..]);
    }

    [Fact]
    public void Ways_and_relations_get_a_point()
    {
        // A square with a hole in its middle, whose outline comes in two pieces, and a line.
        var (records, report) = Read(string.Join(",\n",
            Corner(1, 50.1, 10.1), Corner(2, 50.1, 10.5), Corner(3, 50.5, 10.5), Corner(4, 50.5, 10.1),
            Corner(5, 50.2, 10.2), Corner(6, 50.2, 10.35), Corner(7, 50.4, 10.35), Corner(8, 50.4, 10.2),
            Way(1, [1, 2, 3, 4, 1], """ "name": "Square", "leisure": "park" """),
            Way(2, [1, 2, 3], null), Way(3, [3, 4, 1], null), Way(4, [5, 6, 7, 8, 5], null),
            Way(5, [1, 2, 99, 3], """ "name": "Line", "historic": "citywalls" """),
            Way(6, [98, 99], """ "name": "Cut off", "leisure": "park" """),
            Relation(1, "multipolygon", [2, 3, 4], """ "name": "Ring", "leisure": "park" """),
            Relation(2, "route", [2, 3], """ "name": "Route", "tourism": "attraction" """)));

        var positions = records.ToDictionary(record => record.ExternalId, record => record.Claims.Position);
        Assert.Equal(["relation/1", "way/1", "way/5"], positions.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(new Position(50.3, 10.3), positions["way/1"]);
        // The middle is in the hole. The part to the right of it is wider.
        Assert.Equal(new Position(50.3, 10.425), positions["relation/1"]);
        Assert.Contains(positions["way/5"], new List<Position> { new(50.1, 10.1), new(50.1, 10.5), new(50.5, 10.5) });
        Assert.Contains("0 skipped without a usable name, 1 without a position", report);
    }

    [Fact]
    public void A_district_is_the_point_with_its_name()
    {
        var (records, _) = Read(string.Join(",\n",
            Corner(1, 50.1, 10.1), Corner(2, 50.1, 10.5), Corner(3, 50.5, 10.5),
            Node(4, """ "name": "Oldtown", "place": "suburb", "tourism": "attraction" """),
            Way(1, [1, 2, 3, 1], """ "name": "Oldtown", "place": "suburb" """),
            Way(2, [1, 2, 3, 1], """ "name": "Example Estate", "place": "neighbourhood" """),
            Way(3, [1, 2, 3, 1], """ "name": "Lantern Quarter", "place": "quarter", "tourism": "attraction" """),
            Way(4, [1, 2, 3, 1], """ "name": "Market Square", "place": "square" """)));

        Assert.Equal(
            ["node/4 place=suburb", "way/3 tourism=attraction", "way/4 place=square"],
            records.Select(record => $"{record.ExternalId} {record.Claims.SourceCategory![^1]}").Order(StringComparer.Ordinal));
    }

    private static string Node(long id, string tags, double lat = 50.5, double lon = 10.5) =>
        FormattableString.Invariant($$"""{"kind": "node", "id": {{id}}, "lat": {{lat}}, "lon": {{lon}}, "tags": { {{tags}} } }""");

    private static string Corner(long id, double lat, double lon) =>
        FormattableString.Invariant($$"""{"kind": "node", "id": {{id}}, "lat": {{lat}}, "lon": {{lon}}}""");

    private static string Way(long id, long[] nodes, string? tags) =>
        $$"""{"kind": "way", "id": {{id}}, "refs": [{{string.Join(", ", nodes)}}]{{(tags is null ? "" : $", \"tags\": {{{tags}}}")}}}""";

    private static string Relation(long id, string type, long[] ways, string tags) =>
        $$"""
        {"kind": "relation", "id": {{id}}, "refs": [{{string.Join(", ", ways)}}],
         "ref_types": [{{string.Join(", ", ways.Select(_ => "\"way\""))}}], "tags": {"type": "{{type}}", {{tags}} } }
        """;

    private static (List<SourceRecord> Records, List<string> Report) Read(string objects)
    {
        using var places = OsmFiles.Load($"[{objects}]");
        return (places.Read().ToList(), places.Report().ToList());
    }
}
