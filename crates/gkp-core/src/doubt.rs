//! Whether the position of a place can be right.
//!
//! Some sources take over places that people created wherever they were at that moment: a museum in a suburb that is only
//! the memory of a visit, an airport in the middle of the city. How sure the source says it is tells nothing about that.
//! These rules are for places that only such sources know. Whoever was there needs no other sign.
use crate::geo::{Position, distance};
use crate::text::{CITY, connects, fold, keys_of, word_weight};
use serde::{Deserialize, Serialize};

#[derive(Debug, Deserialize)]
pub struct Request {
    pub position: Position,
    /// The broad kind of the place, such as sights. Missing when nobody knows it.
    #[serde(default)]
    pub group: Option<String>,
    /// Places of the category cover hectares, so that an address may be far from the middle.
    #[serde(default)]
    pub spacious: bool,
    #[serde(default)]
    pub street: Option<String>,
    /// More is known than what the place is called, what it is and where: a phone, a website, hours.
    #[serde(default)]
    pub described: bool,
    #[serde(default)]
    pub postcode: Option<Postcode>,
    /// The places with the same name, see [`called`], whose position is certain.
    #[serde(default)]
    pub namesakes: Vec<Namesake>,
}

/// Where the places with the postcode of the place are.
#[derive(Debug, Deserialize)]
pub struct Postcode {
    /// The middle of them. A few wrong ones do not move it.
    #[serde(flatten)]
    pub position: Position,
    /// Half of them are closer to the middle than this. In some countries a postcode is one side of a street, in others a town.
    pub metres: f64,
    pub places: u32,
}

#[derive(Debug, Deserialize)]
pub struct Namesake {
    #[serde(flatten)]
    pub position: Position,
    #[serde(default)]
    pub group: Option<String>,
    #[serde(default)]
    pub spacious: bool,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize)]
#[serde(rename_all = "snake_case")]
pub enum Doubt {
    /// The address is somewhere else.
    Address,
    /// Nothing but the name is known.
    OnlyName,
    /// The place of this name is somewhere else, and nothing says that this is another one.
    Namesake,
}

/// Fewer places say nothing about where a postcode is.
const PLACES: u32 = 4;

/// So many times as far from the middle as most of its places is nowhere near a postcode.
const SPREAD: f64 = 4.0;

/// Up to here, in metres, an address may be inaccurate, and two entries may mean one place.
const ADDRESS: f64 = 1000.0;
const SPOT: f64 = 1500.0;
const SPACIOUS: f64 = 3000.0;

pub fn judge(place: &Request) -> Option<Doubt> {
    if place.postcode.as_ref().is_some_and(|postcode| contradicts(place, postcode)) {
        Some(Doubt::Address)
    } else if place.street.is_none() && !place.described {
        Some(Doubt::OnlyName)
    } else if place.street.is_none() && is_elsewhere(place) {
        Some(Doubt::Namesake)
    } else {
        None
    }
}

fn contradicts(place: &Request, postcode: &Postcode) -> bool {
    let near = if place.spacious { SPACIOUS } else { ADDRESS };
    postcode.places >= PLACES && distance(place.position, postcode.position) > near.max(SPREAD * postcode.metres)
}

/// Whether all places of this name and kind are at one spot, and this one is not there. A name that is in several places,
/// such as that of a church, proves nothing.
fn is_elsewhere(place: &Request) -> bool {
    let Some(group) = &place.group else { return false };
    let known: Vec<&Namesake> = place.namesakes.iter().filter(|n| n.group.as_ref() == Some(group)).collect();
    let Some(first) = known.first() else { return false };
    let reach = if place.spacious || known.iter().any(|n| n.spacious) { SPACIOUS } else { SPOT };
    known.iter().all(|n| distance(first.position, n.position) <= reach && distance(place.position, n.position) > reach)
}

#[derive(Debug, Deserialize)]
pub struct CalledRequest {
    pub names: Vec<String>,
    /// The towns the place may be in.
    #[serde(default)]
    pub towns: Vec<String>,
}

#[derive(Debug, PartialEq, Serialize)]
pub struct Called {
    pub names: Vec<String>,
}

/// The names to find namesakes by: the search keys without the town that some sources add in front or at the end.
pub fn called(request: &CalledRequest) -> Called {
    let towns: Vec<String> = request.towns.iter().map(|town| fold(town)).filter(|town| !town.is_empty()).collect();
    let mut names: Vec<String> = keys_of(&request.names).iter().map(|key| without_town(key, &towns)).collect();
    names.sort_unstable();
    names.dedup();
    Called { names }
}

fn without_town(name: &str, towns: &[String]) -> String {
    let words: Vec<&str> = name.split(' ').collect();
    let is_town = |words: &[&str]| matches!(words, [word] if word_weight(word) == CITY) || towns.contains(&words.join(" "));
    // The `Museum of Example` is no museum of nothing, and the `Example Museum` is not any museum.
    let ends = |rest: &[&str]| !rest.last().is_some_and(|w| connects(w)) && rest.iter().any(|w| word_weight(w) >= 1.0);
    let end = (1..words.len()).find(|i| is_town(&words[*i..]) && ends(&words[..*i])).unwrap_or(words.len());
    let words = &words[..end];
    // In front it is more often a part of the name: `Example Bridge` is not called `Bridge`.
    let start = (1..words.len()).find(|i| is_town(&words[..*i]) && words.len() - i > 1).unwrap_or(0);
    words[start..].join(" ")
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::{Value, json};

    /// Metres to the north of one point.
    fn at(metres: f64) -> Value {
        json!({ "lat": 48.2 + metres / 111_195.0, "lon": 16.37 })
    }

    fn known(metres: f64, more: Value) -> Value {
        let mut place = at(metres);
        place.as_object_mut().unwrap().insert("group".into(), "sight".into());
        place.as_object_mut().unwrap().extend(more.as_object().unwrap().clone());
        place
    }

    /// A museum with a phone and without a street, if nothing else is said.
    fn doubt(more: Value) -> Option<Doubt> {
        let mut place = json!({ "position": at(0.0), "group": "sight", "described": true });
        place.as_object_mut().unwrap().extend(more.as_object().unwrap().clone());
        judge(&serde_json::from_value(place).unwrap())
    }

    fn postcode(metres: f64, spread: f64, places: u32) -> Value {
        let mut postcode = at(metres);
        postcode.as_object_mut().unwrap().extend(json!({ "metres": spread, "places": places }).as_object().unwrap().clone());
        postcode
    }

    #[test]
    fn an_address_somewhere_else_is_a_contradiction() {
        let street = |postcode: Value| doubt(json!({ "street": "Beispielweg 1", "postcode": postcode }));
        assert_eq!(street(postcode(1200.0, 30.0, 12)), Some(Doubt::Address));
        assert_eq!(street(postcode(800.0, 30.0, 12)), None);
        assert_eq!(street(postcode(1200.0, 30.0, 3)), None, "three places may all be wrong");
        assert_eq!(street(postcode(2500.0, 700.0, 900)), None, "the postcode of a whole town");
        assert_eq!(street(postcode(3500.0, 700.0, 900)), Some(Doubt::Address));
        let park = |metres: f64| doubt(json!({ "street": "Parkweg", "spacious": true, "postcode": postcode(metres, 30.0, 12) }));
        assert_eq!((park(2500.0), park(3500.0)), (None, Some(Doubt::Address)));
    }

    #[test]
    fn a_name_alone_is_no_evidence() {
        assert_eq!(doubt(json!({ "described": false })), Some(Doubt::OnlyName));
        assert_eq!(doubt(json!({ "described": false, "street": "Beispielweg 1" })), None);
        assert_eq!(doubt(json!({})), None);
        assert_eq!(doubt(json!({ "described": false, "group": null })), Some(Doubt::OnlyName));
    }

    #[test]
    fn the_known_place_of_the_name_is_somewhere_else() {
        let namesakes = |known: Value| doubt(json!({ "namesakes": known }));
        assert_eq!(namesakes(json!([known(4000.0, json!({}))])), Some(Doubt::Namesake));
        assert_eq!(namesakes(json!([known(900.0, json!({}))])), None, "it means this one");
        assert_eq!(namesakes(json!([known(2500.0, json!({ "spacious": true }))])), None);
        assert_eq!(namesakes(json!([known(4000.0, json!({ "group": "transport" }))])), None, "the station of the same name");
        let terminal = json!([known(4000.0, json!({})), known(4300.0, json!({}))]);
        assert_eq!(namesakes(terminal), Some(Doubt::Namesake), "two at one spot");
        let churches = json!([known(4000.0, json!({})), known(-9000.0, json!({}))]);
        assert_eq!(namesakes(churches), None, "a name that many have");
        let branch = json!({ "street": "Beispielweg 1", "namesakes": [known(4000.0, json!({}))] });
        assert_eq!(doubt(branch), None, "it has an address of its own");
        assert_eq!(doubt(json!({ "group": null, "namesakes": [known(4000.0, json!({ "group": null }))] })), None);
    }

    #[test]
    fn the_town_is_no_part_of_the_name() {
        let called = |name: &str, towns: &[&str]| {
            let request = json!({ "names": [name], "towns": towns });
            called(&serde_json::from_value(request).unwrap()).names
        };
        for name in ["Glasmuseum Nord", "Glasmuseum Nord, Musterstadt", "Musterstadt Glasmuseum Nord", "GLASMUSEUM NORD (Wien)"] {
            assert_eq!(called(name, &["", "Musterstadt"]), ["glasmuseum nord"], "{name}");
        }
        assert_eq!(called("Glasmuseum Bad Muster", &["Bad Muster"]), ["glasmuseum"]);
        for name in
            ["Museum of Musterstadt", "Museum Musterstadt", "Musterstadt", "Musterstadt Glasmuseum", "Glasmuseum Neumusterstadt"]
        {
            assert_eq!(called(name, &["Musterstadt"]), [name.to_lowercase()]);
        }
        assert_eq!(called("Haus für Glas", &[]), ["haus fuer glas", "haus fur glas"]);
    }
}
