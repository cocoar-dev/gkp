//! Turns what sources and people say about a place into the facts the catalog publishes.
//!
//! - Something a person entered wins over imported claims.
//! - It is `conflicting` when an imported claim contradicts it that the person did not know at the time.
//! - A pinned entry wins without a conflict, until it is retracted or expires.
//! - Without an entry the policy of the host decides which source is preferred per attribute.
use crate::geo::{Position, distance};
use crate::matching::{same_phone, website_key};
use crate::text::fold;
use serde::{Deserialize, Serialize};
use serde_json::Value;
use std::collections::BTreeMap;

#[derive(Debug, Deserialize)]
pub struct Request {
    /// The current time in UTC as ISO 8601. The engine has no clock.
    pub now: String,
    #[serde(default)]
    pub policy: Policy,
    pub items: Vec<Place>,
}

#[derive(Debug, Default, Deserialize)]
pub struct Policy {
    /// Sources in the order of preference, for attributes without an order of their own.
    #[serde(default)]
    pub default: Vec<String>,
    #[serde(default)]
    pub attributes: BTreeMap<String, Vec<String>>,
    /// How likely a traveller looks for a place of a category, from 0 to 1.
    #[serde(default)]
    pub weights: BTreeMap<String, f64>,
    /// Sources whose people look at the place, so that a place they have is where they say.
    #[serde(default)]
    pub surveyed: Vec<String>,
}

#[derive(Debug, Deserialize)]
pub struct Place {
    pub id: String,
    #[serde(default)]
    pub entries: Vec<Entry>,
    #[serde(default)]
    pub records: Vec<Record>,
}

/// A value entered by a person for one attribute.
#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Entry {
    pub id: String,
    pub attribute: String,
    pub value: Value,
    #[serde(default)]
    pub pinned: bool,
    /// UTC in ISO 8601. From then on the entry no longer counts.
    #[serde(default)]
    pub valid_until: Option<String>,
    /// The imported values the person saw, by source. A merged place can have several records of one source.
    #[serde(default)]
    pub known: BTreeMap<String, Vec<Value>>,
    /// 0 for the place itself, more for places merged into it. The lowest wins.
    #[serde(default)]
    pub rank: u32,
}

/// What one source says about the place.
#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Record {
    pub id: String,
    pub source: String,
    pub claims: BTreeMap<String, Value>,
    /// How sure the source is, from 0 to 1. Decides between two records of one source.
    #[serde(default)]
    pub confidence: Option<f64>,
    #[serde(default)]
    pub rank: u32,
    /// The source says this under no identifier any more, or uses the identifier for another place now. It speaks
    /// for the place only while no other record of the source does.
    #[serde(default)]
    pub superseded: bool,
    /// The source knows an encyclopedia that has the place.
    #[serde(default)]
    pub notable: bool,
    /// In how many languages an encyclopedia has an article about the place, when the source counts them.
    #[serde(default)]
    pub articles: u32,
}

#[derive(Debug, Serialize)]
pub struct Response {
    pub items: Vec<Resolved>,
}

#[derive(Debug, Serialize)]
pub struct Resolved {
    pub id: String,
    pub facts: BTreeMap<String, Fact>,
    /// How likely a traveller looks for this very place, from 0 to 1.
    pub prominence: f64,
    /// Somebody who knows says where it is. Otherwise its position may be doubtful, see [`crate::doubt`].
    pub confirmed: bool,
}

#[derive(Debug, PartialEq, Serialize)]
pub struct Fact {
    pub value: Value,
    pub state: State,
    pub origin: Origin,
    /// Values that differ from the published one.
    #[serde(skip_serializing_if = "Vec::is_empty")]
    pub alternatives: Vec<Claim>,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize)]
#[serde(rename_all = "snake_case")]
pub enum State {
    Known,
    Conflicting,
}

#[derive(Debug, Clone, PartialEq, Serialize)]
#[serde(rename_all = "snake_case")]
pub enum Origin {
    Entry(String),
    Record(String),
}

#[derive(Debug, Clone, PartialEq, Serialize)]
pub struct Claim {
    pub value: Value,
    pub origin: Origin,
}

pub fn resolve_all(request: Request) -> Result<Response, String> {
    if !is_utc(&request.now) {
        return Err("'now' must be UTC in ISO 8601, such as 2026-12-22T08:00:00Z".into());
    }
    let items = request.items.iter().map(|p| resolve(p, &request.policy, &request.now)).collect();
    Ok(Response { items })
}

/// UTC times of one format compare correctly as text.
fn is_utc(time: &str) -> bool {
    time.len() >= 20 && time.ends_with('Z') && time.as_bytes()[10] == b'T'
}

fn resolve(place: &Place, policy: &Policy, now: &str) -> Resolved {
    let current = |source: &str| place.records.iter().any(|r| !r.superseded && r.source == source);
    let records: Vec<&Record> = place.records.iter().filter(|r| !r.superseded || !current(&r.source)).collect();
    let mut names: Vec<&str> = records.iter().flat_map(|r| r.claims.keys().map(String::as_str)).collect();
    names.extend(place.entries.iter().map(|e| e.attribute.as_str()));
    names.sort_unstable();
    names.dedup();
    let facts: BTreeMap<_, _> =
        names.into_iter().filter_map(|a| Some((a.to_owned(), decide(place, &records, a, policy, now)?))).collect();
    let entered = facts.get("position").is_some_and(|f| matches!(f.origin, Origin::Entry(_)));
    let confirmed = entered || records.iter().any(|r| policy.surveyed.contains(&r.source));
    Resolved { id: place.id.clone(), prominence: prominence(&records, &facts, &policy.weights), confirmed, facts }
}

/// With articles in so many languages nothing can be better known.
const WORLD_FAMOUS: f64 = 100.0;

fn prominence(records: &[&Record], facts: &BTreeMap<String, Fact>, weights: &BTreeMap<String, f64>) -> f64 {
    let text = |attribute: &str| facts.get(attribute).and_then(|f| f.value.as_str());
    let weight = text("category").and_then(|c| weights.get(c)).copied().unwrap_or(0.0);
    // What a person entered is as certain as it gets. Not every source says how sure it is.
    let curated = facts.values().any(|f| matches!(f.origin, Origin::Entry(_)));
    let certain = records.iter().map(|r| r.confidence.unwrap_or(0.8)).fold(if curated { 1.0 } else { 0.0 }, f64::max);
    // A shop that has an article of its own is one that people travel to.
    let weight = if records.iter().any(|r| r.notable) { 0.45 + 0.3 * weight } else { 0.7 * weight };
    // Every small museum has an article in one language. What the world knows has one in many, whatever its category.
    let articles = records.iter().map(|r| r.articles).max().unwrap_or(0);
    let fame = (f64::from(articles).ln_1p() / WORLD_FAMOUS.ln_1p()).min(1.0);
    let weight = weight + (1.0 - weight) * fame;
    let closed = if text("operating_status") == Some("permanently_closed") { 0.1 } else { 1.0 };
    weight * (0.5 + 0.5 * certain) * closed
}

fn decide(place: &Place, records: &[&Record], attribute: &str, policy: &Policy, now: &str) -> Option<Fact> {
    let order = policy.attributes.get(attribute).unwrap_or(&policy.default);
    let mut records: Vec<(&Record, &Value)> =
        records.iter().filter_map(|r| Some((*r, r.claims.get(attribute).filter(|v| !v.is_null())?))).collect();
    records.sort_by(|(a, _), (b, _)| {
        let preference = |r: &Record| order.iter().position(|s| *s == r.source).unwrap_or(order.len());
        preference(a)
            .cmp(&preference(b))
            .then(a.rank.cmp(&b.rank))
            .then(b.confidence.unwrap_or(0.0).total_cmp(&a.confidence.unwrap_or(0.0)))
            .then_with(|| a.id.cmp(&b.id))
    });
    let mut entries: Vec<&Entry> = place
        .entries
        .iter()
        .filter(|e| e.attribute == attribute && e.valid_until.as_deref().is_none_or(|until| until > now))
        .collect();
    entries.sort_by(|a, b| a.rank.cmp(&b.rank).then_with(|| b.id.cmp(&a.id)));

    let mut claims = entries
        .iter()
        .map(|e| Claim { value: e.value.clone(), origin: Origin::Entry(e.id.clone()) })
        .chain(records.iter().map(|(r, v)| Claim { value: (*v).clone(), origin: Origin::Record(r.id.clone()) }));
    let published = claims.next()?;
    let mut alternatives: Vec<Claim> = Vec::new();
    for claim in claims {
        let known = std::iter::once(&published).chain(&alternatives).any(|c| equivalent(attribute, &c.value, &claim.value));
        if !known {
            alternatives.push(claim);
        }
    }
    let conflicting = entries.first().is_some_and(|entry| {
        !entry.pinned
            && records.iter().any(|(record, value)| {
                let seen = entry.known.get(&record.source).is_some_and(|k| k.iter().any(|k| equivalent(attribute, k, value)));
                !seen && !equivalent(attribute, &entry.value, value)
            })
    });
    let state = if conflicting { State::Conflicting } else { State::Known };
    Some(Fact { value: published.value, state, origin: published.origin, alternatives })
}

/// Whether two values say the same, so that another spelling is no contradiction.
pub fn equivalent(attribute: &str, a: &Value, b: &Value) -> bool {
    if a == b {
        return true;
    }
    let texts = || Some((a.as_str()?, b.as_str()?));
    match attribute {
        "position" => {
            let point = |v: &Value| Some(Position { lat: v.get("lat")?.as_f64()?, lon: v.get("lon")?.as_f64()? });
            matches!((point(a), point(b)), (Some(a), Some(b)) if distance(a, b) <= 25.0)
        }
        "phone" => texts().is_some_and(|(a, b)| same_phone(a, b) == Some(true)),
        "website" => texts().is_some_and(|(a, b)| website_key(a) == website_key(b)),
        "address" => ["street", "postcode", "locality", "country"].iter().all(|part| {
            let text = |v: &Value| v.get(part).and_then(Value::as_str).map(fold).filter(|t| !t.is_empty());
            match (text(a), text(b)) {
                (Some(a), Some(b)) => a.replace("strasse", "str") == b.replace("strasse", "str"),
                _ => true,
            }
        }),
        "name" => texts().is_some_and(|(a, b)| fold(a) == fold(b)),
        _ => false,
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    const NOW: &str = "2026-12-22T08:00:00Z";

    fn facts(place: Value) -> BTreeMap<String, Fact> {
        let request = json!({
            "now": NOW,
            "policy": { "default": ["alpha", "beta"], "attributes": { "opening_hours": ["beta", "alpha"] } },
            "items": [place],
        });
        resolve_all(serde_json::from_value(request).unwrap()).unwrap().items.remove(0).facts
    }

    #[test]
    fn a_place_everybody_knows_is_prominent() {
        let prominence = |extra: Value| {
            let mut record = json!({ "id": "1", "source": "alpha", "claims": { "category": "museum" } });
            record.as_object_mut().unwrap().extend(extra.as_object().unwrap().clone());
            let request =
                json!({ "now": NOW, "policy": { "weights": { "museum": 0.9 } }, "items": [{ "id": "p", "records": [record] }] });
            resolve_all(serde_json::from_value(request).unwrap()).unwrap().items[0].prominence
        };
        let known = prominence(json!({ "notable": true }));
        assert!(known > prominence(json!({ "confidence": 1.0 })));
        assert!(prominence(json!({ "confidence": 1.0 })) > prominence(json!({ "confidence": 0.2 })));
        let closed = json!({ "notable": true, "claims": { "category": "museum", "operating_status": "permanently_closed" } });
        assert!(known > 5.0 * prominence(closed));
        assert_eq!(prominence(json!({ "claims": { "category": "warehouse" } })), 0.0);
        let shop = json!({ "notable": true, "claims": { "category": "shop" } });
        assert!(prominence(shop) > prominence(json!({ "confidence": 0.2 })));
    }

    #[test]
    fn fame_counts_more_than_the_category() {
        let prominence = |category: &str, articles: u32| {
            let record = json!({ "id": "1", "source": "alpha", "claims": { "category": category }, "notable": true, "articles": articles });
            let policy = json!({ "weights": { "museum": 1.0, "castle": 0.6 } });
            let request = json!({ "now": NOW, "policy": policy, "items": [{ "id": "p", "records": [record] }] });
            resolve_all(serde_json::from_value(request).unwrap()).unwrap().items[0].prominence
        };
        assert!(prominence("castle", 60) > prominence("museum", 3));
        assert!(prominence("museum", 3) > prominence("museum", 0));
        assert!(prominence("museum", 60) > prominence("castle", 60));
        assert!(prominence("museum", 500) <= 1.0);
    }

    #[test]
    fn who_was_there_confirms_the_position() {
        let confirmed = |place: Value| {
            let request = json!({ "now": NOW, "policy": { "surveyed": ["beta"] }, "items": [place] });
            resolve_all(serde_json::from_value(request).unwrap()).unwrap().items[0].confirmed
        };
        let point = json!({ "lat": 48.2, "lon": 16.37 });
        let imported = record("1", "alpha", json!({ "position": point }));
        let entry = |attribute: &str, value: Value| json!({ "id": "e", "attribute": attribute, "value": value });
        assert!(!confirmed(json!({ "id": "p", "records": [imported] })));
        assert!(confirmed(json!({ "id": "p", "records": [imported, record("2", "beta", json!({ "name": "Example" }))] })));
        assert!(confirmed(json!({ "id": "p", "records": [imported], "entries": [entry("position", point.clone())] })));
        assert!(!confirmed(json!({ "id": "p", "records": [imported], "entries": [entry("phone", json!("+43 1 234"))] })));
    }

    fn record(id: &str, source: &str, claims: Value) -> Value {
        json!({ "id": id, "source": source, "claims": claims })
    }

    #[test]
    fn a_place_needs_no_source() {
        let facts = facts(json!({ "id": "p", "entries": [{ "id": "e", "attribute": "name", "value": "Example" }] }));
        assert_eq!(facts["name"].value, "Example");
        assert_eq!(facts["name"].state, State::Known);
        assert_eq!(facts["name"].origin, Origin::Entry("e".into()));
    }

    #[test]
    fn the_policy_orders_sources_per_attribute() {
        let facts = facts(json!({ "id": "p", "records": [
            record("b", "beta", json!({ "name": "Beta", "opening_hours": { "v": 2 } })),
            record("a", "alpha", json!({ "name": "Alpha", "opening_hours": { "v": 1 }, "phone": null })),
        ] }));
        assert_eq!(facts["name"].value, "Alpha");
        assert_eq!(facts["name"].alternatives[0].value, "Beta");
        assert_eq!(facts["opening_hours"].value, json!({ "v": 2 }));
        assert!(!facts.contains_key("phone"));
    }

    #[test]
    fn a_correction_holds_while_the_source_repeats_itself() {
        let place = |now_claimed: &str| {
            json!({ "id": "p",
                "entries": [{ "id": "e", "attribute": "name", "value": "Right", "known": { "alpha": ["Wrong"] } }],
                "records": [record("a", "alpha", json!({ "name": now_claimed }))] })
        };
        for (claim, state) in
            [("Wrong", State::Known), ("WRONG", State::Known), ("Right", State::Known), ("Third", State::Conflicting)]
        {
            let facts = facts(place(claim));
            assert_eq!(facts["name"].value, "Right", "{claim}");
            assert_eq!(facts["name"].state, state, "{claim}");
        }
    }

    #[test]
    fn a_correction_knows_every_record_of_a_source() {
        let facts = facts(json!({ "id": "p",
            "entries": [{ "id": "e", "attribute": "name", "value": "Right", "known": { "alpha": ["Wrong", "Other"] } }],
            "records": [record("a", "alpha", json!({ "name": "Wrong" })), record("b", "alpha", json!({ "name": "Other" }))] }));
        assert_eq!(facts["name"].state, State::Known);
    }

    #[test]
    fn a_superseded_record_speaks_only_while_no_other_of_its_source_does() {
        let old = json!({ "id": "a", "source": "alpha", "superseded": true, "confidence": 1.0,
            "claims": { "name": "Old", "phone": "+43 1 234567" } });
        let alone = facts(json!({ "id": "p", "records": [old, record("b", "beta", json!({ "name": "Beta" }))] }));
        assert_eq!((&alone["name"].value, alone["phone"].origin.clone()), (&json!("Old"), Origin::Record("a".into())));
        let replaced = facts(json!({ "id": "p", "records": [old, record("n", "alpha", json!({ "name": "New" }))] }));
        assert_eq!(replaced["name"].value, "New");
        assert!(replaced["name"].alternatives.is_empty() && !replaced.contains_key("phone"));
    }

    #[test]
    fn a_first_import_shows_its_contradiction() {
        let facts = facts(json!({ "id": "p",
            "entries": [{ "id": "e", "attribute": "website", "value": "https://www.example.com" }],
            "records": [record("a", "alpha", json!({ "website": "https://other.example", "phone": "+43 1 234567" }))] }));
        assert_eq!(facts["website"].state, State::Conflicting);
        assert_eq!(facts["phone"].value, "+43 1 234567");
    }

    #[test]
    fn a_pinned_entry_never_conflicts_and_an_expired_one_never_counts() {
        let place = |extra: Value| {
            let mut entry = json!({ "id": "e", "attribute": "name", "value": "Mine" });
            entry.as_object_mut().unwrap().extend(extra.as_object().unwrap().clone());
            json!({ "id": "p", "entries": [entry], "records": [record("a", "alpha", json!({ "name": "Theirs" }))] })
        };
        let pinned = facts(place(json!({ "pinned": true })));
        assert_eq!((pinned["name"].value.as_str(), pinned["name"].state), (Some("Mine"), State::Known));
        assert_eq!(facts(place(json!({ "validUntil": NOW })))["name"].value, "Theirs");
        assert_eq!(facts(place(json!({ "validUntil": "2026-12-23T00:00:00Z" })))["name"].value, "Mine");
    }

    #[test]
    fn entries_of_the_place_win_over_those_of_a_merged_one() {
        let facts = facts(json!({ "id": "p", "entries": [
            { "id": "z", "attribute": "name", "value": "Merged", "rank": 1 },
            { "id": "a", "attribute": "name", "value": "Own" },
            { "id": "m", "attribute": "phone", "value": "+43 1 234567", "rank": 1 },
        ] }));
        assert_eq!(facts["name"].value, "Own");
        assert_eq!(facts["phone"].value, "+43 1 234567");
    }

    #[test]
    fn another_spelling_is_no_other_value() {
        for (attribute, a, b, same) in [
            ("position", json!({ "lat": 48.2, "lon": 16.37 }), json!({ "lat": 48.2001, "lon": 16.37 }), true),
            ("position", json!({ "lat": 48.2, "lon": 16.37 }), json!({ "lat": 48.201, "lon": 16.37 }), false),
            ("address", json!({ "street": "Burgring 7" }), json!({ "street": "BURGRING 7", "locality": "Wien" }), true),
            ("address", json!({ "street": "Burgring 7" }), json!({ "street": "Burgring 5" }), false),
            ("phone", json!("0043 1 2345678"), json!("+43 1 234 56 78"), true),
            ("category", json!("museum"), json!("gallery"), false),
        ] {
            assert_eq!(equivalent(attribute, &a, &b), same, "{attribute} {a} {b}");
        }
    }

    #[test]
    fn refuses_a_time_it_cannot_compare() {
        let request = |now: &str| Request { now: now.into(), policy: Policy::default(), items: vec![] };
        assert!(resolve_all(request("2026-12-22T09:00:00+01:00")).is_err());
        assert!(resolve_all(request(NOW)).is_ok());
    }
}
