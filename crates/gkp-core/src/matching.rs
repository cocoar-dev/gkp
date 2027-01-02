//! Proposes which catalog place a source record describes. A wrong link mixes two businesses, a missed one only
//! leaves a duplicate, so every doubt ends in `uncertain` and is left to the host.
use crate::geo::{Position, distance};
use crate::text::{CITY, Trigrams, fold, transliterate, trigrams, word_weight, written_out};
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
    /// The broad kind of the category: a museum and a gallery may be one place, a museum and a bank hardly. Missing when
    /// the category only says that a source did not know better.
    #[serde(default)]
    pub category_group: Option<String>,
    /// Places of the category cover hectares: one source puts a park in its middle, another one at its gate.
    #[serde(default)]
    pub spacious: bool,
    /// Whether places of the category have others in them, such as a district. Missing without a category.
    #[serde(default)]
    pub area: Option<bool>,
    /// Businesses of the category come and go in rooms that stay: another name there is another place.
    #[serde(default)]
    pub tenant: bool,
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

/// From here names agree but for their spelling and words that say little.
const SAME_NAME: f64 = 0.85;

/// From here two names may mean one place when something else speaks for it.
const ALIKE: f64 = 0.6;

/// Sources put the same place up to this far apart, at its door or in the middle of the building.
const AT_THE_DOOR: f64 = 40.0;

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

/// So close to its coordinates a place is what an identifier says, whatever its name, unless it is a tenant.
const IDENTIFIED: f64 = 150.0;

/// Whole parks and airports are further from the middle that another source gives them.
const IDENTIFIED_SPACIOUS: f64 = 3000.0;

/// Which of the candidates a record is about when each of them names the identifier of the record. That says more than
/// any likeness. The distance shows where somebody mistook it for the company or the district, and the name where a shop
/// has the identifier of its building or of the shop before.
pub fn identify(request: &Request) -> Decision {
    let record = Prepared::new(&request.record);
    let mut found: Vec<Found> = request
        .candidates
        .iter()
        .filter_map(|candidate| {
            let place = Prepared::new(&candidate.description);
            let metres = distance(record.of.position, place.of.position);
            let name = name_similarity(&record, &place);
            let reach = if place.of.spacious { IDENTIFIED_SPACIOUS } else { MAX_METRES };
            let common = Common::new(metres, &record, &place);
            (metres <= IDENTIFIED && !place.of.tenant || metres <= reach && name >= ALIKE).then(|| Found {
                fit: Fit::Sure,
                support: common.support(),
                evidence: common.evidence(&candidate.id, name, Outcome::Uncertain),
            })
        })
        .collect();
    // A source has the towers of a bridge as places of their own, and the item is about only one of them.
    found.sort_by(|a, b| b.order().partial_cmp(&a.order()).unwrap_or(std::cmp::Ordering::Equal));
    let mut evidence: Vec<Evidence> = found.into_iter().map(|f| f.evidence).collect();
    if let Some(best) = evidence.first_mut() {
        best.verdict = Outcome::Same;
    }
    evidence.truncate(5);
    let id = evidence.first().map(|e| e.id.clone());
    Decision { outcome: if id.is_some() { Outcome::Same } else { Outcome::New }, id, evidence }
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
    numbers: Option<Numbers>,
}

impl Glance {
    fn new(of: &Prepared) -> Self {
        let Position { lat, lon } = of.of.position;
        Self {
            lat,
            lon,
            width: DEGREE * (lat.abs() + 0.01).min(90.0).to_radians().cos(),
            phone: of.phone.as_deref().and_then(|p| p[p.len() - 6..].parse().ok()),
            street: of.street.is_some(),
            numbers: of.street.as_ref().and_then(|s| s.numbers),
        }
    }

    /// Whether [`Common::is_worth_a_look`] can be true. Cheaper, and wrong only in saying yes.
    fn may_fit(&self, other: &Glance) -> bool {
        let apart = (self.lon - other.lon).abs();
        let (north, east) = ((self.lat - other.lat).abs() * DEGREE, apart.min(360.0 - apart) * self.width);
        let square = north * north + east * east;
        let within = |metres: f64| square <= metres * metres;
        let other_number = both(&self.numbers, &other.numbers, Numbers::overlap) == Some(false);
        within(NEXT_DOOR)
            || within(NEIGHBOURS) && !other_number
            || within(MAX_METRES)
                && (self.phone.is_some() && self.phone == other.phone || self.street && other.street && !other_number)
    }
}

/// A record that fits one place, with the evidence for it.
#[derive(Debug, Deserialize)]
pub struct Link {
    pub place: String,
    pub metres: f64,
    pub name: f64,
    pub reasons: Vec<String>,
}

/// Which links of one source stand. For a source two records are two places, so of several that fit one place only the
/// closest describes it.
pub fn accept(links: &[Link]) -> Vec<bool> {
    let closeness = |link: &Link| closeness(link.name, link.reasons.iter().map(String::as_str), link.metres);
    let mut best: HashMap<&str, usize> = HashMap::new();
    for (i, link) in links.iter().enumerate() {
        let first = best.entry(&link.place).or_insert(i);
        if closeness(link) > closeness(&links[*first]) {
            *first = i;
        }
    }
    links.iter().enumerate().map(|(i, link)| best[link.place.as_str()] == i).collect()
}

type Closeness = (bool, i32, f64, f64);

/// Orders what fits: the same name first, then what else agrees, then the better name and the shorter distance.
fn closeness<'a>(name: f64, reasons: impl Iterator<Item = &'a str>, metres: f64) -> Closeness {
    let agrees = |reason: &str| i32::from(reason.starts_with("same_")) - i32::from(reason.starts_with("other_"));
    (name >= SAME_NAME, reasons.map(agrees).sum(), name, -metres)
}

/// How well a place fits a record.
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord)]
enum Fit {
    No,
    /// For a person to decide.
    Maybe,
    /// Good enough as long as no other place could be meant.
    Likely,
    Sure,
}

/// A place that is or may be the described one.
struct Found {
    fit: Fit,
    support: Support,
    evidence: Evidence,
}

/// Phone, website, address and kind: whether they contradict, are not known or agree.
type Support = [Option<bool>; 4];

impl Found {
    /// The highest is the closest.
    fn order(&self) -> (Closeness, std::cmp::Reverse<String>) {
        let Evidence { id, metres, name, reasons, .. } = &self.evidence;
        (closeness(*name, reasons.iter().copied(), *metres), std::cmp::Reverse(id.clone()))
    }

    fn same_address(&self) -> bool {
        let [_, _, address, _] = self.support;
        address == Some(true)
    }
}

/// The one that is meant when several places fit. They are most likely duplicates of each other, so it has to have the
/// name of the record, and none of the others may have a fact in its favour that it lacks.
fn clearly_best<'a>(places: &[&'a Found]) -> Option<&'a Found> {
    let best = places.iter().copied().reduce(|best, f| if f.order() > best.order() { f } else { best })?;
    let agrees = |fact: Option<bool>| fact == Some(true);
    let lacks_nothing = |other: &&Found| best.support.iter().zip(other.support).all(|(a, b)| agrees(*a) || !agrees(b));
    (best.evidence.name >= SAME_NAME && places.iter().all(lacks_nothing)).then_some(best)
}

fn conclude(mut found: Vec<Found>, incomplete: bool) -> Decision {
    // `Friends of the Castle` next to the gate is not the castle when that is a place of its own a little further.
    if found.iter().any(|f| f.evidence.name >= SAME_NAME) {
        for f in found.iter_mut().filter(|f| f.fit == Fit::Sure && f.evidence.name < SAME_NAME && !f.same_address()) {
            f.fit = Fit::Likely;
        }
    }
    let sure: Vec<&Found> = found.iter().filter(|f| f.fit == Fit::Sure).collect();
    let likely = found.iter().filter(|f| f.fit == Fit::Likely).count();
    let rivals = found.iter().filter(|f| f.fit == Fit::Likely || f.evidence.name >= SAME_NAME).count();
    let least = if sure.is_empty() && likely == 1 && rivals == 1 && !incomplete { Fit::Likely } else { Fit::Sure };
    let best = clearly_best(&sure).map(|f| f.evidence.id.clone());
    for Found { fit, evidence, .. } in &mut found {
        let same = *fit >= least && best.as_ref().is_none_or(|id| *id == evidence.id);
        evidence.verdict = if same { Outcome::Same } else { Outcome::Uncertain };
    }
    let mut evidence: Vec<Evidence> = found.into_iter().map(|f| f.evidence).collect();
    evidence.sort_by(|a, b| {
        let order = |e: &Evidence| (e.verdict != Outcome::Same, -e.name, e.metres);
        order(a).partial_cmp(&order(b)).unwrap_or(std::cmp::Ordering::Equal).then_with(|| a.id.cmp(&b.id))
    });
    let same = evidence.iter().filter(|e| e.verdict == Outcome::Same).count();
    let outcome = match same {
        1 => Outcome::Same,
        0 if evidence.is_empty() && !incomplete => Outcome::New,
        _ => Outcome::Uncertain, // of two places that fit alike nothing says which one is meant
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
    category: bool,
    spacious: bool,
}

impl Common {
    fn new(metres: f64, a: &Prepared, b: &Prepared) -> Self {
        Self {
            metres,
            phone: both(&a.phone, &b.phone, |a, b| phones_agree(a, b)),
            website: both(&a.website, &b.website, |a, b| a == b),
            street: both(&a.street, &b.street, Street::agrees),
            group: both(&a.of.category_group, &b.of.category_group, |a, b| a == b),
            category: both(&a.of.category, &b.of.category, |a, b| a == b) == Some(true),
            spacious: a.of.spacious && b.of.spacious,
        }
    }

    fn support(&self) -> Support {
        [self.phone, self.website, self.street, self.group]
    }

    /// Whether any name could make this more than two neighbours. Comparing names takes the most time.
    fn is_worth_a_look(&self) -> bool {
        let &Self { metres, phone, street, .. } = self;
        metres <= NEXT_DOOR
            || metres <= NEIGHBOURS && street != Some(false)
            || metres <= MAX_METRES && (street == Some(true) || phone == Some(true))
    }

    fn fit(&self, name: f64) -> Fit {
        let &Self { metres, phone, website, street, group, category, spacious } = self;
        let same_name = name >= SAME_NAME;
        let alike = name >= ALIKE;
        // A chain shares its website, sometimes even one phone number, between branches: contact data only
        // supports a name and never replaces it.
        let same_contact = phone == Some(true) || website == Some(true);
        let other_contact = !same_contact && (phone == Some(false) || website == Some(false));
        let (same_street, other_street) = (street == Some(true), street == Some(false));
        let other_kind = group == Some(false);

        // A house at a corner has two addresses, and sources often are wrong by a door.
        let sure = metres <= AT_THE_DOOR
            && (same_name && (same_contact || same_street || !other_kind && !(other_street && other_contact))
                || same_street && !other_kind && (alike || name >= 0.25 && phone == Some(true)))
            || metres <= 150.0 && same_name && (same_contact || same_street) && !other_street && !other_kind
            || metres <= NEXT_DOOR && alike && same_contact && !other_street && !other_kind;
        let likely = !other_street
            && !other_kind
            && (metres <= if spacious && category { NEIGHBOURS } else { NEXT_DOOR } && same_name
                || metres <= AT_THE_DOOR && alike && category && !other_contact);
        // What has the name of a square is often something else at the square.
        let maybe = metres <= AT_THE_DOOR && alike
            || metres <= NEXT_DOOR && alike && !other_kind
            || metres <= NEIGHBOURS && same_name && !other_street && !other_kind
            || metres <= MAX_METRES && same_name && (same_street || phone == Some(true))
            || metres <= 60.0 && phone == Some(true);
        match () {
            _ if sure => Fit::Sure,
            _ if likely => Fit::Likely,
            _ if maybe => Fit::Maybe,
            _ => Fit::No,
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

/// Many a shop is called like its district, and is never the district.
fn is_inside(a: &Prepared, b: &Prepared) -> bool {
    both(&a.of.area, &b.of.area, |a, b| a == b) == Some(false)
}

/// The evidence for a place that is or may be the described one. Its verdict depends on the other places.
fn propose(id: &str, record: &Prepared, place: &Prepared) -> Option<Found> {
    let metres = distance(record.of.position, place.of.position);
    if metres > MAX_METRES || is_inside(record, place) {
        return None;
    }
    let common = Common::new(metres, record, place);
    if !common.is_worth_a_look() {
        return None;
    }
    let name = name_similarity(record, place);
    let fit = common.fit(name);
    (fit != Fit::No).then(|| Found { fit, support: common.support(), evidence: common.evidence(id, name, Outcome::Uncertain) })
}

#[derive(Debug, Deserialize)]
pub struct ContinuityRequest {
    pub before: Description,
    pub after: Description,
}

#[derive(Debug, PartialEq, Serialize)]
pub struct Judgement {
    /// Whether both descriptions are about the same place.
    pub outcome: Outcome,
    pub evidence: Evidence,
}

/// A provider may reuse an identifier after a move or for the next business at an address.
pub fn continuity(request: &ContinuityRequest) -> Judgement {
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
    Judgement { outcome, evidence: common.evidence("", name, outcome) }
}

/// Two places of the catalog.
#[derive(Debug, Deserialize)]
pub struct DuplicateRequest {
    pub place: Description,
    pub other: Description,
}

/// Further apart two places of the same name are branches, or two gates of one park.
const DUPLICATE: f64 = 50.0;

/// Whether the catalog has a place twice. For a source two records are two places, although many have some places twice,
/// so [`decide`] never compares the records of one source with each other.
pub fn duplicate(request: &DuplicateRequest) -> Judgement {
    let (place, other) = (Prepared::new(&request.place), Prepared::new(&request.other));
    let common = Common::new(distance(place.of.position, other.of.position), &place, &other);
    let name = name_similarity(&place, &other);
    let outcome = match () {
        // The museum and its shop share the name, the address and the phone.
        _ if common.metres > DUPLICATE || name < SAME_NAME || common.group == Some(false) || is_inside(&place, &other) => {
            Outcome::New
        }
        _ if common.phone == Some(true) && common.street == Some(true) => Outcome::Same,
        _ => Outcome::Uncertain,
    };
    Judgement { outcome, evidence: common.evidence("", name, outcome) }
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

/// Umlauts count in both spellings: `Prückel` is `Pruckel` to one source and `Prueckel` to another.
fn spellings(text: &str) -> Vec<String> {
    let mut keys = vec![fold(text), transliterate(text)];
    keys.dedup();
    keys
}

impl<'a> Name<'a> {
    fn new(text: &'a str, key: &str, locality: &str) -> Self {
        let word = |w: &str| Word {
            weight: if locality.split(' ').any(|l| l == w) { CITY } else { word_weight(w) },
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

/// The numbers of a house, which can have several: `48-50`.
#[derive(Debug, Clone, Copy, PartialEq)]
pub(crate) struct Numbers {
    from: u32,
    until: u32,
}

impl Numbers {
    /// Reads `14`, `14a` and `48-50`. In `5/13` the second number is a door.
    pub(crate) fn new(word: &str) -> Option<Self> {
        fn number(text: &str) -> Option<(u32, &str)> {
            let end = text.find(|c: char| !c.is_ascii_digit()).unwrap_or(text.len());
            Some((text[..end].parse().ok()?, &text[end..]))
        }
        let (from, rest) = number(word)?;
        let rest = rest.trim_start_matches(|c: char| c.is_alphabetic());
        let until = rest.strip_prefix('-').and_then(number).map(|(until, _)| until);
        Some(Self { from, until: until.filter(|until| (from..from.saturating_add(100)).contains(until)).unwrap_or(from) })
    }

    pub(crate) fn overlap(&self, other: &Self) -> bool {
        self.from <= other.until && other.from <= self.until
    }
}

/// A street without its gaps, and the numbers of the house, both as far as they are known.
struct Street {
    name: String,
    trigrams: Trigrams,
    numbers: Option<Numbers>,
}

impl Street {
    /// Of `Ground Floor, 9 Example Street, Town` the part with a street and a number. Without one the first with a street.
    fn new(street: &str) -> Option<Self> {
        let street = street.replace('–', "-").replace(" - ", "-");
        let (mut name, mut numbers) = (String::new(), None);
        for (i, part) in street.split(',').enumerate() {
            let (found, number) = Self::read(part);
            match (found.is_empty(), number) {
                (false, Some(Numbers { from: 1000.., .. })) if i > 0 => {} // a town with its postcode
                (false, Some(number)) => return Some(Self::with(found, Some(number))),
                (false, None) if name.is_empty() => name = found,
                (true, Some(number)) => numbers = numbers.or(Some(number)),
                _ => {}
            }
        }
        (!name.is_empty() || numbers.is_some()).then(|| Self::with(name, numbers))
    }

    fn with(name: String, numbers: Option<Numbers>) -> Self {
        Self { trigrams: trigrams(&name), name, numbers }
    }

    /// The street and the number of one part, as far as it has them.
    fn read(part: &str) -> (String, Option<Numbers>) {
        let (mut name, mut numbers) = (String::new(), None);
        let is_number = |word: &str| word.starts_with(|c: char| c.is_ascii_digit());
        let mut words = part.split_whitespace().peekable();
        while let Some(word) = words.next() {
            if is_number(word) {
                numbers = numbers.or_else(|| Numbers::new(word));
                // Some write the number first. What follows after both is a door or a town.
                if name.is_empty() {
                    continue;
                }
                break;
            }
            let key = fold(word);
            // `Unit 5` and `Flat A` are inside the house.
            let is_door =
                matches!(key.as_str(), "unit" | "units" | "flat" | "shop" | "suite" | "level" | "kiosk" | "stand" | "top");
            if is_door && words.next_if(|next| is_number(next) || next.len() == 1).is_some() {
                continue;
            }
            for word in key.split(' ').filter(|w| !w.is_empty()) {
                match word {
                    "floor" => return (String::new(), None),
                    "the" => {}
                    "st" | "saint" if name.is_empty() => name.push_str("sankt"),
                    w if w.ends_with("str") => name.extend([w, "asse"]),
                    w if w.len() > 4 && w.ends_with("pl") => name.extend([w, "atz"]),
                    w => name.push_str(written_out(w)),
                }
            }
        }
        (name, numbers)
    }

    fn agrees(&self, other: &Self) -> bool {
        let numbers = both(&self.numbers, &other.numbers, Numbers::overlap).unwrap_or(true);
        let same = || !self.name.is_empty() && self.name == other.name;
        numbers && (same() || self.trigrams.similarity(&other.trigrams, 0.7) > 0.0)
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
            spacious: false,
            area: None,
            tenant: false,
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

    fn identified(record: Description, places: Vec<Description>) -> Option<String> {
        let candidates =
            places.into_iter().enumerate().map(|(i, description)| Candidate { id: i.to_string(), description }).collect();
        identify(&Request { record, candidates, incomplete: false }).id
    }

    #[test]
    fn an_identifier_needs_no_name_next_door() {
        let mut park = at("Royal Botanic Garden", 1_800.0);
        assert_eq!(identified(at("Botanic Garden", 0.0), vec![park.clone()]), None);
        park.spacious = true;
        assert_eq!(identified(at("Botanic Garden", 0.0), vec![park]).as_deref(), Some("0"));
        assert_eq!(identified(at("Town Hall", 0.0), vec![at("Rathauskeller", 140.0)]).as_deref(), Some("0"));
        let mut shop = at("Example Books", 2.0);
        assert!(identified(at("Former Pharmacy", 0.0), vec![shop.clone()]).is_some());
        shop.tenant = true;
        assert_eq!(identified(at("Former Pharmacy", 0.0), vec![shop.clone()]), None);
        assert!(identified(at("Example Bookshop", 0.0), vec![shop]).is_some());
        assert_eq!(identified(at("Example District", 0.0), vec![at("Council Office", 400.0)]), None);
        assert_eq!(identified(at("Old Theatre", 0.0), vec![at("Old Theatre", 1_100.0)]), None);
        assert_eq!(identified(at("Old Theatre", 0.0), vec![]), None);
    }

    #[test]
    fn an_identifier_means_one_of_several_places() {
        let places = vec![at("Hospital, Children's Ward", 0.0), at("Example Hospital", 90.0), at("Example Hospital", 60.0)];
        let decision = identify(&Request {
            record: at("Example Hospital", 0.0),
            candidates: places
                .into_iter()
                .enumerate()
                .map(|(i, description)| Candidate { id: i.to_string(), description })
                .collect(),
            incomplete: false,
        });
        let verdicts: Vec<_> = decision.evidence.iter().map(|e| (e.id.as_str(), e.verdict)).collect();
        assert_eq!(verdicts, [("2", Outcome::Same), ("1", Outcome::Uncertain), ("0", Outcome::Uncertain)]);
        assert_eq!(decision.id.as_deref(), Some("2"));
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
    fn of_two_equal_candidates_the_nearer_one_is_meant() {
        let decide = |a, b| decide_between(at("Example Inn", 5.0), vec![at("Example Inn", a), at("Example Inn", b)]);
        assert_eq!(decide(0.0, 12.0).id.as_deref(), Some("place-0"));
        assert_eq!(decide(12.0, 0.0).id.as_deref(), Some("place-1"));
        // Never by the order in which the host passes them on.
        assert_eq!(decide(5.0, 5.0).id.as_deref(), Some("place-0"));
        assert_eq!(decide(0.0, 12.0).evidence.len(), 2);
    }

    #[test]
    fn a_source_has_some_places_twice() {
        let place = |metres, phone: &str, street: &str, group: &str| {
            let known = |value: &str| (!value.is_empty()).then(|| value.to_string());
            let mut d = at("Example Books", metres);
            (d.phone, d.street, d.category_group) = (known(phone), known(street), known(group));
            d
        };
        let judge = |other| {
            let place = place(0.0, "+43 1 5550100", "Hauptstraße 12", "shopping");
            duplicate(&DuplicateRequest { place, other }).outcome
        };
        assert_eq!(judge(place(30.0, "01 5550100", "Hauptstr. 12", "shopping")), Outcome::Same);
        // One of both is not enough: a chain has one phone, and a house has several shops.
        assert_eq!(judge(place(30.0, "01 5550100", "", "shopping")), Outcome::Uncertain);
        assert_eq!(judge(place(30.0, "", "Hauptstr. 12", "")), Outcome::Uncertain);
        assert_eq!(judge(place(30.0, "01 5550199", "Hauptstr. 12", "shopping")), Outcome::Uncertain);
        // Something else in it, and another branch.
        assert_eq!(judge(place(5.0, "01 5550100", "Hauptstr. 12", "food")), Outcome::New);
        assert_eq!(judge(place(80.0, "01 5550100", "Hauptstr. 12", "shopping")), Outcome::New);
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
    fn an_address_has_many_spellings() {
        let agree = |a: &str, b: &str| Street::new(a).unwrap().agrees(&Street::new(b).unwrap());
        for (a, b) in [
            ("Ringstraße 16", "16 Ringstraße"),
            ("Ringstraße 50", "48-50 RINGSTRASSE"),
            ("Ringstr. 48 - 50", "Ringstraße 50a"),
            ("Ringstraße 5", "Ringstr. 5/13, 1010 Wien"),
            ("Ringstraße 5 Top 3", "5 Ringstraße, 1010 Wien"),
            ("St.-Example-Platz 1", "Sankt-Example-Pl. 1"),
            ("Ringstraße", "Ringstraße 7"),
            ("Ringstraße 7, 1010 Wien", "Ringstraße, 7"),
            ("Center Top 27a, Ringstraße 7", "Ringstr. 7"),
            ("9 Little Example Street", "Ground Floor, 9 Little Example St"),
            ("101 Example Lane", "Unit 2, Example Centre, 101 Example Ln, Town"),
            ("35 New Broadway", "FLAT A, 35 NEW BROADWAY"),
            ("1st Floor, 87 The Example", "87 Example"),
            ("High Road", "730-732 High Rd"),
            ("12 North Row", "12 N Row"),
            ("4 St John's Place", "4 Saint Johns Pl"),
        ] {
            assert!(agree(a, b), "{a} is {b}");
        }
        for (a, b) in [
            ("Ringstraße 5", "Ringstraße 13"),
            ("Ringstraße 5/13", "Ringstraße 13"),
            ("5 Ringstraße", "5 Seegasse"),
            ("5 High Road, Town", "20 High Rd, Town"),
            ("Unit 5, 1 High Road", "Unit 5, 2 High Road"),
            ("1010 Wien", "Ringstraße 5, 1010 Wien"),
        ] {
            assert!(!agree(a, b), "{a} is not {b}");
        }
    }

    /// Name, metres, category, kind, street and phone.
    type Sketch<'a> = (&'a str, f64, &'a str, &'a str, &'a str, &'a str);

    fn sketch((name, metres, category, group, street, phone): Sketch) -> Description {
        let known = |text: &str| (!text.is_empty()).then(|| text.to_owned());
        Description {
            category: known(category),
            category_group: known(group),
            street: known(street),
            phone: known(phone),
            ..at(name, metres)
        }
    }

    #[test]
    fn what_everybody_sees_needs_no_person() {
        let same: [(Sketch, Sketch); 7] = [
            // The entrance is around the corner.
            (
                ("Noodle Example", 11.0, "fast_food", "food", "Ringstraße 38", ""),
                ("Noodle Example", 0.0, "restaurant", "food", "Seegasse 1", ""),
            ),
            // One source knows the kind of shop, and the address says the rest.
            (
                ("Dance Example", 7.0, "nightlife", "fun", "Ringstraße 11", ""),
                ("Dance-Example", 0.0, "sport", "sport", "Ringstr. 11", ""),
            ),
            // The full name and the one on the sign.
            (
                ("Example", 8.0, "store", "shopping", "Ringstraße 15", ""),
                ("Example Fashion", 0.0, "store", "shopping", "Ringstr. 15", ""),
            ),
            (
                ("Example Vintage Interieur", 10.0, "store", "shopping", "Ringstraße 28", "01 234 5678"),
                ("Example", 0.0, "store", "shopping", "Ringstr. 28", "+43 1 2345678"),
            ),
            // Nothing but the name and the kind, and nobody else has it.
            (
                ("Example & Mike", 62.0, "store", "shopping", "", ""),
                ("Example & Mike", 0.0, "store", "shopping", "Ringstr. 5", ""),
            ),
            (("Schnipi", 3.0, "fast_food", "food", "", ""), ("Schnipi Schnitzel", 0.0, "fast_food", "food", "Ringstr. 5", "")),
            // Nobody knows the kind.
            (
                ("Example Cleaners", 5.0, "laundry", "service", "", ""),
                ("Example Cleaners", 0.0, "business", "", "Ringstr. 5", ""),
            ),
        ];
        for (record, place) in same {
            assert_eq!(decide_between(sketch(record), vec![sketch(place)]).outcome, Outcome::Same, "{record:?} is {place:?}");
        }
    }

    #[test]
    fn what_is_likely_needs_to_be_the_only_one() {
        let shop = |metres| sketch(("Example & Mike", metres, "store", "shopping", "", ""));
        assert_eq!(decide_between(shop(62.0), vec![shop(0.0)]).outcome, Outcome::Same);
        let decision = decide_between(shop(62.0), vec![shop(0.0), shop(200.0)]);
        assert_eq!((decision.outcome, decision.evidence.len()), (Outcome::Uncertain, 2));
        assert!(decision.evidence.iter().all(|e| e.verdict == Outcome::Uncertain));
        let request = Request {
            record: shop(62.0),
            candidates: vec![Candidate { id: "place".into(), description: shop(0.0) }],
            incomplete: true,
        };
        assert_eq!(decide(&request).outcome, Outcome::Uncertain);
        // One that is certain needs no such caution.
        assert_eq!(decide_between(shop(62.0), vec![shop(60.0), shop(0.0)]).id.as_deref(), Some("place-0"));
    }

    #[test]
    fn a_park_has_a_middle_and_a_gate() {
        let park = |metres, spacious| Description { spacious, ..sketch(("Examplegarten", metres, "park", "nature", "", "")) };
        assert_eq!(decide_between(park(190.0, true), vec![park(0.0, true)]).outcome, Outcome::Same);
        assert_eq!(decide_between(park(190.0, false), vec![park(0.0, false)]).outcome, Outcome::Uncertain);
        assert_eq!(decide_between(park(190.0, true), vec![park(0.0, true), park(30.0, true)]).outcome, Outcome::Uncertain);
    }

    #[test]
    fn a_duplicate_with_a_name_of_its_own_is_not_the_one_meant() {
        let opera = |name, metres, phone| sketch((name, metres, "theatre", "fun", "Ringstr. 2", phone));
        let places = |phone| vec![opera("Example Opera House", 0.0, phone), opera("Exampleoper", 5.0, "")];
        let decision = decide_between(opera("Exampleoper", 30.0, "01 234 5678"), places(""));
        assert_eq!((decision.outcome, decision.id.as_deref()), (Outcome::Same, Some("place-1")));
        assert_eq!(decision.evidence.iter().filter(|e| e.verdict == Outcome::Same).count(), 1);
        // Another number is no reason to prefer a place without one.
        let decision = decide_between(
            opera("Exampleoper", 30.0, "01 234 5678"),
            vec![opera("Example Opera House", 0.0, ""), opera("Exampleoper", 5.0, "01 999 9999")],
        );
        assert_eq!(decision.id.as_deref(), Some("place-1"));
        // The other one has the phone number in its favour.
        let decision = decide_between(opera("Exampleoper", 30.0, "01 234 5678"), places("01 234 5678"));
        assert_eq!(decision.outcome, Outcome::Uncertain);
        // Twice the same: the nearer one.
        let twice = vec![opera("Exampleoper", 0.0, ""), opera("Exampleoper", 5.0, "")];
        assert_eq!(decide_between(opera("Exampleoper", 30.0, ""), twice).id.as_deref(), Some("place-1"));
    }

    #[test]
    fn a_place_of_the_same_name_further_away_raises_a_doubt() {
        let castle = |name, metres, street| Description {
            website: Some("https://example.com/castle".into()),
            ..sketch((name, metres, "historic_site", "sight", street, ""))
        };
        let friends = || castle("Friends of the Castle Example", 0.0, "");
        let record = || castle("Castle Example", 27.0, "Castle Hill");
        assert_eq!(decide_between(record(), vec![friends()]).outcome, Outcome::Same);
        let decision = decide_between(record(), vec![friends(), castle("Castle Example", 110.0, "Example Street 148")]);
        assert_eq!((decision.outcome, decision.evidence.len()), (Outcome::Uncertain, 2));
    }

    #[test]
    fn what_may_be_somebody_else_stays_open() {
        let open: [(Sketch, Sketch); 3] = [
            // The next business may keep the phone.
            (
                ("Example", 5.0, "bar", "food", "Ringstr. 11", "01 234 5678"),
                ("Leopold", 0.0, "bar", "food", "Ringstr. 11", "01 234 5678"),
            ),
            // A memorial at the square.
            (("Mahnmal Example", 26.0, "monument", "sight", "", ""), ("Example", 0.0, "historic_site", "sight", "", "")),
            // Another branch of a chain, or the same one.
            (("Example", 140.0, "store", "shopping", "", ""), ("Example", 0.0, "store", "shopping", "Ringstr. 6", "")),
        ];
        for (record, place) in open {
            assert_eq!(decide_between(sketch(record), vec![sketch(place)]).outcome, Outcome::Uncertain, "{record:?}, {place:?}");
        }
    }

    #[test]
    fn what_is_called_like_the_district_is_not_the_district() {
        let of = |area| Description { area, ..at("Musterviertel", 0.0) };
        let district = of(Some(true));
        assert_eq!(decide_between(district.clone(), vec![of(Some(false))]).outcome, Outcome::New);
        assert_eq!(decide_between(of(Some(false)), vec![district.clone()]).outcome, Outcome::New);
        assert_eq!(decide_between(district.clone(), vec![of(Some(false)), district.clone()]).id.as_deref(), Some("place-1"));
        // Nobody said yet what it is.
        assert_eq!(decide_between(of(None), vec![district.clone()]).outcome, Outcome::Same);
        let twice = |other| duplicate(&DuplicateRequest { place: district.clone(), other }).outcome;
        assert_eq!((twice(of(Some(false))), twice(district.clone())), (Outcome::New, Outcome::Uncertain));
    }

    #[test]
    fn what_is_called_like_the_square_is_not_the_square() {
        let square = ("Exampleplatz", 0.0, "square", "sight", "", "");
        for (name, category, group) in [("Exampleplatz", "station", "transport"), ("Café Exampleplatz", "cafe", "food")] {
            let record = sketch((name, 80.0, category, group, "", ""));
            assert_eq!(decide_between(record, vec![sketch(square)]).outcome, Outcome::New, "{name}");
        }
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
                let category = group != Some(false);
                let common = Common { metres, phone, website, street, group, category, spacious: category };
                assert!(common.is_worth_a_look() || common.fit(1.0) == Fit::No, "{metres} {phone:?} {street:?}");
            }
        }
    }

    #[test]
    fn of_several_records_the_closest_describes_the_place() {
        let link = |place: &str, name, metres, reasons: &[&str]| Link {
            place: place.into(),
            metres,
            name,
            reasons: reasons.iter().map(|r| (*r).into()).collect(),
        };
        let links = [
            link("a", 0.7, 2.0, &["same_kind", "same_phone"]),
            link("b", 0.7, 90.0, &[]),
            link("a", 1.0, 30.0, &["same_kind", "other_phone"]),
            link("c", 1.0, 5.0, &["same_kind"]),
            link("c", 1.0, 20.0, &["same_kind", "same_address"]),
            link("d", 1.0, 20.0, &[]),
            link("d", 1.0, 10.0, &[]),
            link("d", 1.0, 10.0, &[]),
        ];
        assert_eq!(accept(&links), [false, true, true, false, true, false, true, false]);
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
