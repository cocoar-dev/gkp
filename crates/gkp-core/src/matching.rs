//! Proposes which catalog place a source record describes. A wrong link mixes two businesses, a missed one only
//! leaves a duplicate, so every doubt ends in `uncertain` and is left to the host.
use crate::geo::{Position, distance};
use crate::text::{fold, similarity, transliterate};
use serde::{Deserialize, Serialize};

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

#[derive(Debug, Deserialize)]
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

pub fn decide(request: &Request) -> Decision {
    let mut evidence: Vec<Evidence> = request
        .candidates
        .iter()
        .map(|c| compare(&c.id, &request.record, &c.description))
        .filter(|e| e.verdict != Outcome::New)
        .collect();
    evidence.sort_by(|a, b| {
        let order = |e: &Evidence| (e.verdict != Outcome::Same, -e.name, e.metres);
        order(a).partial_cmp(&order(b)).unwrap_or(std::cmp::Ordering::Equal).then_with(|| a.id.cmp(&b.id))
    });
    let same = evidence.iter().filter(|e| e.verdict == Outcome::Same).count();
    let outcome = match same {
        1 => Outcome::Same,
        0 if evidence.is_empty() && !request.incomplete => Outcome::New,
        _ => Outcome::Uncertain, // two places that both fit are most likely duplicates of each other
    };
    let id = (outcome == Outcome::Same).then(|| evidence[0].id.clone());
    evidence.truncate(5);
    Decision { outcome, id, evidence }
}

fn compare(id: &str, record: &Description, place: &Description) -> Evidence {
    let metres = distance(record.position, place.position);
    let name = name_similarity(record, place);
    let mut reasons = Vec::new();

    let phone = record.phone.as_deref().zip(place.phone.as_deref()).and_then(|(a, b)| same_phone(a, b));
    let website = both(&record.website, &place.website, website_key).map(|(a, b)| a == b);
    let street = both(&record.street, &place.street, street_key).map(|(a, b)| same_street(&a, &b));
    let group = both(&record.category_group, &place.category_group, |g| Some(g.to_owned())).map(|(a, b)| a == b);

    for (fact, yes, no) in [
        (phone, "same_phone", "other_phone"),
        (website, "same_website", "other_website"),
        (street, "same_address", "other_address"),
        (group, "same_kind", "other_kind"),
    ] {
        reasons.extend(fact.map(|same| if same { yes } else { no }));
    }
    // A chain shares its website, sometimes even one phone number, between branches: contact data only
    // supports a name and never replaces it.
    let contact = phone == Some(true) || website == Some(true);
    let supported = contact || street == Some(true);
    let contradicted = street == Some(false) || group == Some(false);

    let verdict = if metres <= 40.0 && name >= 0.85 && !contradicted
        || metres <= 150.0 && name >= 0.85 && supported && !contradicted
        || metres <= 100.0 && name >= 0.6 && contact && street != Some(false) && group != Some(false)
    {
        Outcome::Same
    } else if metres <= 100.0 && name >= 0.6
        || metres <= 250.0 && name >= 0.85 && street != Some(false)
        || metres <= 1000.0 && name >= 0.85 && (street == Some(true) || phone == Some(true))
        || metres <= 60.0 && contact && phone == Some(true)
    {
        Outcome::Uncertain
    } else {
        Outcome::New
    };
    Evidence { id: id.to_owned(), verdict, metres: round(metres, 1.0), name: round(name, 100.0), reasons }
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
    let (before, after) = (&request.before, &request.after);
    let mut evidence = compare("", after, before);
    let contact = evidence.reasons.iter().any(|r| matches!(*r, "same_phone" | "same_website"));
    evidence.verdict = match () {
        // Sources correct positions and names all the time; both at once is another place.
        _ if evidence.metres <= 100.0 && (evidence.name >= 0.5 || contact) => Outcome::Same,
        _ if evidence.metres <= 300.0 && evidence.name >= 0.85 => Outcome::Same,
        _ => Outcome::Uncertain,
    };
    Continuity { outcome: evidence.verdict, evidence }
}

/// The best agreement of any name of one side with any name of the other. Umlauts count in both spellings:
/// `Prückel` is `Pruckel` to one source and `Prueckel` to another.
fn name_similarity(a: &Description, b: &Description) -> f64 {
    let mut best: f64 = 0.0;
    for left in std::iter::once(&a.name).chain(&a.aliases) {
        for right in std::iter::once(&b.name).chain(&b.aliases) {
            for spelling in [fold, transliterate] {
                best = best.max(compare_names(&words(left, a, spelling), &words(right, b, spelling)));
            }
        }
    }
    best
}

struct Word {
    text: String,
    weight: f64,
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

fn words(name: &str, of: &Description, spelling: fn(&str) -> String) -> Vec<Word> {
    let locality = of.locality.as_deref().map(spelling).unwrap_or_default();
    spelling(name)
        .split(' ')
        .filter(|w| !w.is_empty())
        .map(|w| Word {
            text: w.to_owned(),
            weight: if locality.split(' ').any(|l| l == w) || matches!(w, "wien" | "vienna" | "london") {
                0.1
            } else if GENERIC.contains(&w) {
                0.3
            } else {
                1.0
            },
        })
        .collect()
}

fn compare_names(a: &[Word], b: &[Word]) -> f64 {
    let joined = |words: &[Word]| words.iter().map(|w| w.text.as_str()).collect::<String>();
    if a.is_empty() || b.is_empty() {
        return 0.0;
    }
    if joined(a) == joined(b) {
        return 1.0; // also `Stephans Dom` and `Stephansdom`
    }
    let covered = |from: &[Word], to: &[Word]| -> f64 {
        from.iter()
            .map(|w| {
                let best = to.iter().map(|o| similarity(&w.text, &o.text)).fold(0.0, f64::max);
                w.weight * if best >= 0.5 { best } else { 0.0 }
            })
            .sum()
    };
    let weight = |words: &[Word]| words.iter().map(|w| w.weight).sum::<f64>();
    (covered(a, b) + covered(b, a)) / (weight(a) + weight(b))
}

fn both<T: AsRef<str>>(a: &Option<T>, b: &Option<T>, key: impl Fn(&str) -> Option<String>) -> Option<(String, String)> {
    Some((key(a.as_ref()?.as_ref())?, key(b.as_ref()?.as_ref())?))
}

/// Whether two numbers reach the same phone, with or without country code. `None` when one is no full number.
pub fn same_phone(a: &str, b: &str) -> Option<bool> {
    let digits = |phone: &str| -> Option<String> {
        // `+43 (0)1` keeps the zero that is only dialled within the country.
        let digits: String = phone.replace("(0)", "").chars().filter(char::is_ascii_digit).collect();
        let digits = digits.trim_start_matches('0');
        (digits.len() >= 6).then(|| digits.to_owned())
    };
    let (a, b) = (digits(a)?, digits(b)?);
    Some(a.ends_with(&b) || b.ends_with(&a))
}

/// Host and path without what does not change the page.
pub fn website_key(website: &str) -> Option<String> {
    let rest = website.trim().to_lowercase();
    let rest = rest.split_once("://").map_or(rest.as_str(), |(_, r)| r);
    let rest = rest.split(['?', '#']).next().unwrap_or_default().trim_end_matches('/');
    let rest = rest.strip_prefix("www.").unwrap_or(rest);
    (!rest.is_empty()).then(|| rest.to_owned())
}

/// Street words and house number, with the common ways to abbreviate a street.
fn street_key(street: &str) -> Option<String> {
    let folded = fold(street);
    let mut key: Vec<String> = Vec::new();
    for word in folded.split(' ').filter(|w| !w.is_empty()) {
        let word = match word {
            "str" | "st" | "street" => "strasse".to_owned(),
            "g" => "gasse".to_owned(),
            "pl" => "platz".to_owned(),
            w if w.ends_with("str") => format!("{w}asse"),
            w if w.len() > 4 && w.ends_with("pl") => format!("{w}atz"),
            w => w.to_owned(),
        };
        key.push(word);
    }
    (!key.is_empty()).then(|| key.join(" "))
}

fn same_street(a: &str, b: &str) -> bool {
    let split = |key: &str| -> (String, Option<String>) {
        let mut name = String::new();
        let mut number = None;
        for word in key.split(' ') {
            if number.is_none() && word.starts_with(|c: char| c.is_ascii_digit()) {
                // 14a and 14 are doors of one building
                number = Some(word.chars().take_while(char::is_ascii_digit).collect());
            } else if number.is_none() {
                name.push_str(word);
            }
        }
        (name, number)
    };
    let ((street_a, number_a), (street_b, number_b)) = (split(a), split(b));
    let number = match (number_a, number_b) {
        (Some(a), Some(b)) => a == b,
        _ => true,
    };
    number && similarity(&street_a, &street_b) >= 0.7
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
