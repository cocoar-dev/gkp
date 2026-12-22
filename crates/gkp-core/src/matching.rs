//! Proposes which catalog place a source record describes. A wrong link mixes two businesses, a missed one only
//! leaves a duplicate, so every doubt ends in `uncertain` and is left to the host.
use crate::geo::{Position, distance};
use crate::text::{Trigrams, fold, transliterate, trigrams};
use serde::{Deserialize, Serialize};
use std::collections::HashMap;

/// What is known about one place or record. Missing fields are neither for nor against a match.
#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Description {
    pub name: String,
    #[serde(default)]
    pub aliases: Vec<String>,
    pub position: Position,
    #[serde(default)]
    pub category: Option<String>,
    /// The broad kind of the category: a museum and a gallery may be one place, a museum and a bank not.
    #[serde(default)]
    pub category_group: Option<String>,
    #[serde(default)]
    pub street: Option<String>,
    #[serde(default)]
    pub locality: Option<String>,
    #[serde(default)]
    pub website: Option<String>,
    #[serde(default)]
    pub phone: Option<String>,
}

#[derive(Debug, Clone, Deserialize)]
pub struct Candidate {
    pub id: String,
    #[serde(flatten)]
    pub description: Description,
}

#[derive(Debug, Deserialize)]
pub struct Request {
    pub record: Description,
    #[serde(default)]
    pub candidates: Vec<Candidate>,
    /// The host found more candidates than it passed on. Then no candidate is ever proof of a new place.
    #[serde(default)]
    pub incomplete: bool,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize)]
#[serde(rename_all = "snake_case")]
pub enum Outcome {
    /// One candidate is the described place.
    Same,
    /// At least one candidate may be the described place.
    Uncertain,
    /// No candidate comes close.
    New,
}

#[derive(Debug, PartialEq, Serialize)]
pub struct Decision {
    pub outcome: Outcome,
    /// The place for `same`.
    pub id: Option<String>,
    /// The candidates that count, the best first.
    pub evidence: Vec<Evidence>,
}

#[derive(Debug, Clone, PartialEq, Serialize)]
pub struct Evidence {
    pub id: String,
    pub verdict: Outcome,
    pub metres: f64,
    pub name: f64,
    pub reasons: Vec<&'static str>,
}

/// Closer than this a place counts even with another address.
const NEXT_DOOR: f64 = 100.0;

/// Further away only an address or a phone number in common makes a place worth a look.
const NEIGHBOURS: f64 = 250.0;

/// Further away nothing is proposed. Whoever selects candidates needs none beyond.
pub const MAX_METRES: f64 = 1000.0;

pub fn decide(request: &Request) -> Decision {
    let record = Prepared::new(&request.record);
    let evidence = request.candidates.iter().filter_map(|c| propose(&c.id, &record, &Prepared::new(&c.description)));
    conclude(evidence.collect(), request.incomplete)
}

/// Many records of one source against all places around them.
#[derive(Debug, Deserialize)]
pub struct AreaRequest {
    pub records: Vec<Description>,
    /// Every place within [`MAX_METRES`] of any of the records.
    pub places: Vec<Candidate>,
}

/// As [`decide`] for each record. The host need not know which places come into question for which record.
pub fn decide_area(request: &AreaRequest) -> Vec<Decision> {
    let mut places: Vec<(&str, Prepared)> =
        request.places.iter().map(|c| (c.id.as_str(), Prepared::new(&c.description))).collect();
    places.sort_by(|(_, a), (_, b)| a.of.position.lat.total_cmp(&b.of.position.lat));
    let glances: Vec<Glance> = places.iter().map(|(_, p)| Glance::new(p)).collect();
    let decide = |record: &Description| {
        let record = Prepared::new(record);
        let glance = Glance::new(&record);
        let reach = MAX_METRES / DEGREE;
        let from = glances.partition_point(|p| p.lat < glance.lat - reach);
        let until = glances.partition_point(|p| p.lat <= glance.lat + reach);
        let near = (from..until).filter(|i| glance.may_fit(&glances[*i]));
        conclude(near.filter_map(|i| propose(places[i].0, &record, &places[i].1)).collect(), false)
    };
    request.records.iter().map(decide).collect()
}

/// Metres of a degree of latitude, a little less than they are.
const DEGREE: f64 = 111_000.0;

/// What rules out most pairs, close together in memory: in a city a record has ten thousands of places around it.
struct Glance {
    lat: f64,
    lon: f64,
    /// Metres of a degree of longitude, a little less than they are.
    width: f64,
    /// The last six digits. Phones that agree share them.
    phone: Option<u32>,
    street: bool,
    /// Streets that agree have the same one, as far as both have any.
    number: Option<u32>,
}

impl Glance {
    fn new(of: &Prepared) -> Self {
        let Position { lat, lon } = of.of.position;
        let number = of.street.as_ref().and_then(|s| s.number.as_deref());
        Self {
            lat,
            lon,
            width: DEGREE * (lat.abs() + 0.01).min(90.0).to_radians().cos(),
            phone: of.phone.as_deref().and_then(|p| p[p.len() - 6..].parse().ok()),
            street: of.street.is_some(),
            number: number.map(|n| n.bytes().fold(0, |sum: u32, b| sum.wrapping_mul(10).wrapping_add(u32::from(b)))),
        }
    }

    /// Whether [`Common::is_worth_a_look`] can be true. Cheaper, and wrong only in saying yes.
    fn may_fit(&self, other: &Glance) -> bool {
        let apart = (self.lon - other.lon).abs();
        let (north, east) = ((self.lat - other.lat).abs() * DEGREE, apart.min(360.0 - apart) * self.width);
        let square = north * north + east * east;
        let within = |metres: f64| square <= metres * metres;
        let other_number = both(&self.number, &other.number, |a, b| a != b) == Some(true);
        within(NEXT_DOOR)
            || within(NEIGHBOURS) && !other_number
            || within(MAX_METRES)
                && (self.phone.is_some() && self.phone == other.phone || self.street && other.street && !other_number)
    }
}

/// A record that fits one place.
#[derive(Debug, Deserialize)]
pub struct Link {
    pub place: String,
}

/// Which links of one source can be made without a person. Two new records that fit the same place contradict each
/// other: at most one of them is right, and nothing says which.
pub fn accept(links: &[Link]) -> Vec<bool> {
    let mut count: HashMap<&str, usize> = HashMap::new();
    for link in links {
        *count.entry(&link.place).or_default() += 1;
    }
    links.iter().map(|link| count[link.place.as_str()] == 1).collect()
}

fn conclude(mut evidence: Vec<Evidence>, incomplete: bool) -> Decision {
    evidence.sort_by(|a, b| {
        let order = |e: &Evidence| (e.verdict != Outcome::Same, -e.name, e.metres);
        order(a).partial_cmp(&order(b)).unwrap_or(std::cmp::Ordering::Equal).then_with(|| a.id.cmp(&b.id))
    });
    let same = evidence.iter().filter(|e| e.verdict == Outcome::Same).count();
    let outcome = match same {
        1 => Outcome::Same,
        0 if evidence.is_empty() && !incomplete => Outcome::New,
        _ => Outcome::Uncertain, // two places that both fit are most likely duplicates of each other
    };
    let id = (outcome == Outcome::Same).then(|| evidence[0].id.clone());
    evidence.truncate(5);
    Decision { outcome, id, evidence }
}

/// A description with everything that is derived from it alone, because one is compared with many others.
struct Prepared<'a> {
    of: &'a Description,
    names: Vec<Name<'a>>,
    phone: Option<String>,
    website: Option<String>,
    street: Option<Street>,
}

impl<'a> Prepared<'a> {
    fn new(of: &'a Description) -> Self {
        let locality = of.locality.as_deref().map(|l| spellings(l).join(" ")).unwrap_or_default();
        let names = std::iter::once(&of.name).chain(&of.aliases);
        Self {
            of,
            names: names.flat_map(|n| spellings(n).into_iter().map(|key| Name::new(n, &key, &locality))).collect(),
            phone: of.phone.as_deref().and_then(phone_key),
            website: of.website.as_deref().and_then(website_key),
            street: of.street.as_deref().and_then(Street::new),
        }
    }
}

/// What two descriptions have in common apart from their names.
struct Common {
    metres: f64,
    phone: Option<bool>,
    website: Option<bool>,
    street: Option<bool>,
    group: Option<bool>,
}

impl Common {
    fn new(metres: f64, a: &Prepared, b: &Prepared) -> Self {
        Self {
            metres,
            phone: both(&a.phone, &b.phone, |a, b| phones_agree(a, b)),
            website: both(&a.website, &b.website, |a, b| a == b),
            street: both(&a.street, &b.street, Street::agrees),
            group: both(&a.of.category_group, &b.of.category_group, |a, b| a == b),
        }
    }

    /// Whether any name could make this more than two neighbours. Comparing names takes the most time.
    fn is_worth_a_look(&self) -> bool {
        let &Self { metres, phone, street, .. } = self;
        metres <= NEXT_DOOR
            || metres <= NEIGHBOURS && street != Some(false)
            || metres <= MAX_METRES && (street == Some(true) || phone == Some(true))
    }

    fn verdict(&self, name: f64) -> Outcome {
        let &Self { metres, phone, website, street, group } = self;
        // A chain shares its website, sometimes even one phone number, between branches: contact data only
        // supports a name and never replaces it.
        let contact = phone == Some(true) || website == Some(true);
        let supported = contact || street == Some(true);
        let contradicted = street == Some(false) || group == Some(false);

        if metres <= 40.0 && name >= 0.85 && !contradicted
            || metres <= 150.0 && name >= 0.85 && supported && !contradicted
            || metres <= NEXT_DOOR && name >= 0.6 && contact && street != Some(false) && group != Some(false)
        {
            Outcome::Same
        } else if metres <= NEXT_DOOR && name >= 0.6
            || metres <= NEIGHBOURS && name >= 0.85 && street != Some(false)
            || metres <= MAX_METRES && name >= 0.85 && (street == Some(true) || phone == Some(true))
            || metres <= 60.0 && contact && phone == Some(true)
        {
            Outcome::Uncertain
        } else {
            Outcome::New
        }
    }

    fn evidence(&self, id: &str, name: f64, verdict: Outcome) -> Evidence {
        let reasons = [
            (self.phone, "same_phone", "other_phone"),
            (self.website, "same_website", "other_website"),
            (self.street, "same_address", "other_address"),
            (self.group, "same_kind", "other_kind"),
        ];
        Evidence {
            id: id.to_owned(),
            verdict,
            metres: round(self.metres, 1.0),
            name: round(name, 100.0),
            reasons: reasons.into_iter().filter_map(|(fact, yes, no)| Some(if fact? { yes } else { no })).collect(),
        }
    }
}

/// The evidence for a place that is or may be the described one.
fn propose(id: &str, record: &Prepared, place: &Prepared) -> Option<Evidence> {
    let metres = distance(record.of.position, place.of.position);
    if metres > MAX_METRES {
        return None;
    }
    let common = Common::new(metres, record, place);
    if !common.is_worth_a_look() {
        return None;
    }
    let name = name_similarity(record, place);
    let verdict = common.verdict(name);
    (verdict != Outcome::New).then(|| common.evidence(id, name, verdict))
}

#[derive(Debug, Deserialize)]
pub struct ContinuityRequest {
    pub before: Description,
    pub after: Description,
}

#[derive(Debug, PartialEq, Serialize)]
pub struct Continuity {
    /// Whether a source that kept its own identifier still describes the same place.
    pub outcome: Outcome,
    pub evidence: Evidence,
}

/// A provider may reuse an identifier after a move or for the next business at an address.
pub fn continuity(request: &ContinuityRequest) -> Continuity {
    let (before, after) = (Prepared::new(&request.before), Prepared::new(&request.after));
    let common = Common::new(distance(before.of.position, after.of.position), &after, &before);
    let name = name_similarity(&after, &before);
    let contact = common.phone == Some(true) || common.website == Some(true);
    let outcome = match () {
        // Sources correct positions and names all the time; both at once is another place.
        _ if common.metres <= 100.0 && (name >= 0.5 || contact) => Outcome::Same,
        _ if common.metres <= 300.0 && name >= 0.85 => Outcome::Same,
        _ => Outcome::Uncertain,
    };
    Continuity { outcome, evidence: common.evidence("", name, outcome) }
}

/// The best agreement of any name of one side with any name of the other.
fn name_similarity(a: &Prepared, b: &Prepared) -> f64 {
    let pairs = a.names.iter().flat_map(|left| b.names.iter().map(move |right| left.similarity(right)));
    pairs.fold(0.0, f64::max)
}

struct Name<'a> {
    text: &'a str,
    /// The key without its gaps.
    joined: String,
    words: Vec<Word>,
    weight: f64,
    /// Those of all words, see [`Trigrams::mask`].
    mask: u64,
}

struct Word {
    weight: f64,
    trigrams: Trigrams,
}

/// Words that say what or where a place is, not which one.
const GENERIC: &[&str] = &[
    "the",
    "der",
    "die",
    "das",
    "am",
    "an",
    "im",
    "in",
    "bei",
    "beim",
    "zum",
    "zur",
    "at",
    "of",
    "and",
    "und",
    "by",
    "restaurant",
    "ristorante",
    "cafe",
    "coffee",
    "bar",
    "hotel",
    "museum",
    "gasthaus",
    "shop",
    "store",
    "filiale",
    "gmbh",
    "kg",
    "og",
    "ag",
    "ltd",
    "inc",
    "co",
    "eu",
];

/// Umlauts count in both spellings: `Prückel` is `Pruckel` to one source and `Prueckel` to another.
fn spellings(text: &str) -> Vec<String> {
    let mut keys = vec![fold(text), transliterate(text)];
    keys.dedup();
    keys
}

impl<'a> Name<'a> {
    fn new(text: &'a str, key: &str, locality: &str) -> Self {
        let word = |w: &str| Word {
            weight: if locality.split(' ').any(|l| l == w) || matches!(w, "wien" | "vienna" | "london") {
                0.1
            } else if GENERIC.contains(&w) {
                0.3
            } else {
                1.0
            },
            trigrams: trigrams(w),
        };
        let words: Vec<Word> = key.split(' ').filter(|w| !w.is_empty()).map(word).collect();
        Self {
            text,
            joined: key.replace(' ', ""),
            weight: words.iter().map(|w| w.weight).sum(),
            mask: words.iter().fold(0, |mask, w| mask | w.trigrams.mask()),
            words,
        }
    }

    fn similarity(&self, other: &Name) -> f64 {
        if self.text == other.text {
            return 1.0; // also a name without any letter
        }
        if self.words.is_empty() || other.words.is_empty() {
            return 0.0;
        }
        if self.joined == other.joined {
            return 1.0; // also `Stephans Dom` and `Stephansdom`
        }
        if self.mask & other.mask == 0 {
            return 0.0;
        }
        (self.covered_by(other) + other.covered_by(self)) / (self.weight + other.weight)
    }

    fn covered_by(&self, other: &Name) -> f64 {
        let covered =
            |w: &Word| w.weight * other.words.iter().map(|o| w.trigrams.similarity(&o.trigrams, 0.5)).fold(0.0, f64::max);
        self.words.iter().map(covered).sum()
    }
}

fn both<T>(a: &Option<T>, b: &Option<T>, agree: impl Fn(&T, &T) -> bool) -> Option<bool> {
    Some(agree(a.as_ref()?, b.as_ref()?))
}

/// Whether two numbers reach the same phone, with or without country code. `None` when one is no full number.
pub fn same_phone(a: &str, b: &str) -> Option<bool> {
    Some(phones_agree(&phone_key(a)?, &phone_key(b)?))
}

fn phones_agree(a: &str, b: &str) -> bool {
    a.ends_with(b) || b.ends_with(a)
}

fn phone_key(phone: &str) -> Option<String> {
    // `+43 (0)1` keeps the zero that is only dialled within the country.
    let digits: String = phone.replace("(0)", "").chars().filter(char::is_ascii_digit).collect();
    let digits = digits.trim_start_matches('0');
    (digits.len() >= 6).then(|| digits.to_owned())
}

/// Host and path without what does not change the page.
pub fn website_key(website: &str) -> Option<String> {
    let rest = website.trim().to_lowercase();
    let rest = rest.split_once("://").map_or(rest.as_str(), |(_, r)| r);
    let rest = rest.split(['?', '#']).next().unwrap_or_default().trim_end_matches('/');
    let rest = rest.strip_prefix("www.").unwrap_or(rest);
    (!rest.is_empty()).then(|| rest.to_owned())
}

/// A street without its gaps and its house number, both as far as they are known.
struct Street {
    name: String,
    trigrams: Trigrams,
    number: Option<String>,
}

impl Street {
    fn new(street: &str) -> Option<Self> {
        let folded = fold(street);
        let (mut name, mut number) = (String::new(), None);
        for word in folded.split(' ').filter(|w| !w.is_empty()) {
            if number.is_some() {
                break;
            }
            if word.starts_with(|c: char| c.is_ascii_digit()) {
                // 14a and 14 are doors of one building
                number = Some(word.chars().take_while(char::is_ascii_digit).collect());
                continue;
            }
            // The common ways to abbreviate a street.
            match word {
                "str" | "st" | "street" => name.push_str("strasse"),
                "g" => name.push_str("gasse"),
                "pl" => name.push_str("platz"),
                w if w.ends_with("str") => name.extend([w, "asse"]),
                w if w.len() > 4 && w.ends_with("pl") => name.extend([w, "atz"]),
                w => name.push_str(w),
            }
        }
        (!name.is_empty() || number.is_some()).then(|| Self { trigrams: trigrams(&name), name, number })
    }

    fn agrees(&self, other: &Self) -> bool {
        let number = both(&self.number, &other.number, |a, b| a == b).unwrap_or(true);
        let same = || !self.name.is_empty() && self.name == other.name;
        number && (same() || self.trigrams.similarity(&other.trigrams, 0.7) > 0.0)
    }
}

fn round(value: f64, scale: f64) -> f64 {
    (value * scale).round() / scale
}

#[cfg(test)]
mod tests {
    use super::*;

    const LAT: f64 = 48.2;
    const LON: f64 = 16.37;

    /// A description `metres` north of a fixed point.
    fn at(name: &str, metres: f64) -> Description {
        Description {
            name: name.into(),
            aliases: vec![],
            position: Position { lat: LAT + metres / 111_195.0, lon: LON },
            category: None,
            category_group: None,
            street: None,
            locality: None,
            website: None,
            phone: None,
        }
    }

    fn decide_between(record: Description, places: Vec<Description>) -> Decision {
        let candidates =
            places.into_iter().enumerate().map(|(i, description)| Candidate { id: format!("place-{i}"), description }).collect();
        decide(&Request { record, candidates, incomplete: false })
    }

    #[test]
    fn links_the_same_name_next_door() {
        let decision = decide_between(at("Café Central", 10.0), vec![at("Cafe Central Wien", 0.0), at("Bank", 5.0)]);
        assert_eq!((decision.outcome, decision.id.as_deref()), (Outcome::Same, Some("place-0")));
    }

    #[test]
    fn knows_a_place_by_an_alias() {
        let mut place = at("St. Stephen's Cathedral", 0.0);
        place.aliases = vec!["Stephansdom".into()];
        assert_eq!(decide_between(at("Stephansdom", 20.0), vec![place]).outcome, Outcome::Same);
    }

    #[test]
    fn umlauts_may_be_written_out() {
        for (record, place) in
            [("Cafe Prueckel", "Café Prückel"), ("Café Prückel", "Cafe Pruckel"), ("Haus Oesterreich", "Haus Österreich")]
        {
            assert_eq!(decide_between(at(record, 15.0), vec![at(place, 0.0)]).outcome, Outcome::Same, "{record}");
        }
    }

    #[test]
    fn keeps_branches_apart() {
        let branch = |metres, street: &str| {
            let mut d = at("Bakery Example", metres);
            d.street = Some(street.into());
            d.website = Some("https://www.example.com/".into());
            d
        };
        let decision = decide_between(branch(200.0, "Ringstraße 20"), vec![branch(0.0, "Ringstr. 4")]);
        assert_eq!(decision.outcome, Outcome::New);
        assert_eq!(decide_between(branch(90.0, "Ringstraße 4a"), vec![branch(0.0, "RINGSTR 4")]).outcome, Outcome::Same);
    }

    #[test]
    fn two_equal_candidates_stay_open() {
        let decision = decide_between(at("Example Inn", 5.0), vec![at("Example Inn", 0.0), at("Example Inn", 12.0)]);
        assert_eq!((decision.outcome, decision.id), (Outcome::Uncertain, None));
        assert_eq!(decision.evidence.len(), 2);
    }

    #[test]
    fn another_business_at_the_address_is_new() {
        let shop = |name: &str| {
            let mut d = at(name, 0.0);
            d.street = Some("Hauptstraße 12".into());
            d
        };
        assert_eq!(decide_between(shop("Burger Palace"), vec![shop("Restaurant Luigi")]).outcome, Outcome::New);
    }

    #[test]
    fn another_kind_with_the_same_name_stays_open() {
        let kind = |group: &str| {
            let mut d = at("Albertina", 0.0);
            d.category_group = Some(group.into());
            d
        };
        assert_eq!(decide_between(kind("food"), vec![kind("sight")]).outcome, Outcome::Uncertain);
    }

    #[test]
    fn the_same_phone_under_another_name_stays_open() {
        let phone = |name: &str, number: &str| {
            let mut d = at(name, 0.0);
            d.phone = Some(number.into());
            d
        };
        let decision = decide_between(phone("Trattoria Nova", "01 234 5678"), vec![phone("Luigi", "+43 1 2345678")]);
        assert_eq!(decision.outcome, Outcome::Uncertain);
    }

    #[test]
    fn a_shared_generic_word_is_no_match() {
        assert_eq!(decide_between(at("Hotel Post", 10.0), vec![at("Hotel Adler", 0.0)]).outcome, Outcome::New);
        assert_eq!(decide_between(at("Museum Wien", 10.0), vec![at("Hotel Wien", 0.0)]).outcome, Outcome::New);
    }

    #[test]
    fn an_incomplete_selection_never_proves_a_new_place() {
        let request = Request { record: at("Example", 0.0), candidates: vec![], incomplete: true };
        assert_eq!(decide(&request).outcome, Outcome::Uncertain);
    }

    #[test]
    fn an_area_decides_as_each_record_alone() {
        let names = ["Café Central", "Bakery Example", "Example Inn", "Inn Example"];
        let streets = [None, Some("Ringstraße 4"), Some("Ringstr. 90"), Some("Ringstraße"), Some("Am Hof 4")];
        let phones = [None, Some("+43 1 2345678"), Some("01 234 5678"), Some("+43 1 9945678")];
        for (lat, lon) in [(48.2, 16.37), (-33.9, 180.0), (71.0, -8.0), (0.0, 0.0)] {
            let spread = |count: usize, step: f64| {
                (0..count).map(move |i| {
                    let (angle, metres) = (i as f64 * 2.4, i as f64 * step);
                    let east = lon + metres * angle.sin() / (111_195.0 * f64::to_radians(lat).cos());
                    Description {
                        position: Position {
                            lat: lat + metres * angle.cos() / 111_195.0,
                            lon: if east > 180.0 { east - 360.0 } else { east },
                        },
                        street: streets[i % 5].map(Into::into),
                        phone: phones[i / 3 % 4].map(Into::into),
                        ..at(names[i % 4], 0.0)
                    }
                })
            };
            let places: Vec<Candidate> = spread(160, 7.0)
                .enumerate()
                .map(|(i, description)| Candidate { id: format!("place-{i}"), description })
                .collect();
            let records: Vec<Description> = spread(80, 15.0).collect();
            let decisions = decide_area(&AreaRequest { records: records.clone(), places: places.clone() });
            assert!(decisions.iter().any(|d| d.evidence.iter().any(|e| e.metres > NEIGHBOURS)));
            assert_eq!(decisions.len(), records.len());
            for (record, decision) in records.into_iter().zip(decisions) {
                assert_eq!(decision, decide(&Request { record, candidates: places.clone(), incomplete: false }));
            }
        }
    }

    #[test]
    fn what_is_not_worth_a_look_is_new() {
        let facts = [None, Some(true), Some(false)];
        for metres in [0.0, 60.0, 100.0, 101.0, 150.0, 250.0, 251.0, 1000.0, 1001.0] {
            for (phone, website, street, group) in facts
                .iter()
                .flat_map(|p| facts.map(|w| (p, w)))
                .flat_map(|(p, w)| facts.map(|s| (p, w, s)))
                .flat_map(|(p, w, s)| facts.map(|g| (*p, w, s, g)))
            {
                let common = Common { metres, phone, website, street, group };
                assert!(common.is_worth_a_look() || common.verdict(1.0) == Outcome::New, "{metres} {phone:?} {street:?}");
            }
        }
    }

    #[test]
    fn records_that_fit_one_place_contradict_each_other() {
        let links = ["a", "b", "a", "c"].map(|place| Link { place: place.into() });
        assert_eq!(accept(&links), [false, true, false, true]);
    }

    #[test]
    fn a_name_without_letters_is_still_the_same() {
        let judge = |before, after| continuity(&ContinuityRequest { before, after }).outcome;
        assert_eq!(judge(at("!!!", 0.0), at("!!!", 0.0)), Outcome::Same);
        assert_eq!(judge(at("!!!", 0.0), at("???", 0.0)), Outcome::Uncertain);
    }

    #[test]
    fn a_kept_identifier_is_no_proof() {
        let judge = |before, after| continuity(&ContinuityRequest { before, after }).outcome;
        assert_eq!(judge(at("Restaurant Luigi", 0.0), at("Ristorante Luigi", 30.0)), Outcome::Same);
        assert_eq!(judge(at("McDonalds", 0.0), at("McDonald's", 0.0)), Outcome::Same);
        assert_eq!(judge(at("Restaurant Luigi", 0.0), at("Burger Palace", 0.0)), Outcome::Uncertain);
        assert_eq!(judge(at("Restaurant Luigi", 0.0), at("Restaurant Luigi", 2500.0)), Outcome::Uncertain);
    }

    #[test]
    fn compares_contact_data_by_content() {
        for national in ["01 234 5678", "+43 (0)1 234 56 78", "0043 1 2345678"] {
            assert_eq!(same_phone(national, "+43 1 2345678"), Some(true), "{national}");
        }
        assert_eq!(same_phone("+43 1 2345678", "+43 1 2345679"), Some(false));
        assert_eq!(same_phone("133", "+43 1 2345133"), None);
        assert_eq!(website_key("http://www.example.com/a/?utm=1"), website_key("https://example.com/a"));
        assert_ne!(website_key("https://example.com/a"), website_key("https://example.com/b"));
    }
}
