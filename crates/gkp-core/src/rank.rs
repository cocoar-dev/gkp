//! Orders the candidates of a search. The host selects them from its index, whatever that is.
use crate::address::{Asked as AskedAddress, Found, Score};
use crate::geo::{Position, distance};
use crate::text::{fold, similarity, tells_apart, transliterate, word_weight, written_out};
use serde::{Deserialize, Serialize};

#[derive(Debug, Default, Deserialize)]
pub struct Request {
    /// Every key of the query text, see [`crate::text::keys`]. Empty when only the area matters.
    pub query: Vec<String>,
    /// The landmarks that a part of the query names, see [`crate::text::Split`].
    #[serde(default)]
    pub landmarks: Vec<Landmark>,
    /// The ways to read the query as a kind of place and where to look for it, see [`crate::text::KindSplit`].
    #[serde(default)]
    pub kinds: Vec<Kind>,
    /// The query as it was written, when it has an address, see [`crate::address::Lookup`].
    #[serde(default)]
    pub address: Option<String>,
    pub candidates: Vec<Candidate>,
    pub limit: usize,
}

#[derive(Debug, Deserialize)]
pub struct Kind {
    #[serde(default)]
    pub address: Option<String>,
    pub landmark: Vec<String>,
    pub metres: f64,
}

#[derive(Debug, Deserialize)]
pub struct Landmark {
    /// The part of the query.
    pub key: String,
    #[serde(flatten)]
    pub position: Position,
}

#[derive(Debug, Default, Deserialize)]
pub struct Candidate {
    pub id: String,
    pub keys: Vec<String>,
    /// What the place is called first. The other keys are from its other names. Without it all count the same.
    #[serde(default)]
    pub name: String,
    /// Street, postcode and town as the place has them. They tell apart what has the same name.
    #[serde(default)]
    pub address: String,
    /// The street alone, with the number of the house.
    #[serde(default)]
    pub street: String,
    #[serde(default)]
    pub position: Option<Position>,
    /// The query is the name of its category: every museum is an answer to `museum`.
    #[serde(default)]
    pub named: bool,
    /// Which of the kinds of the request the place is, by their position there.
    #[serde(default)]
    pub kinds: Vec<usize>,
    /// How likely a traveller looks for such a place at all, from 0 to 1.
    #[serde(default)]
    pub prominence: f64,
    /// Distance to the point of interest, when there is one.
    #[serde(default)]
    pub metres: Option<f64>,
    /// The place may well be somewhere else, see [`crate::doubt`]. It comes after all others, however well its name fits.
    #[serde(default)]
    pub doubtful: bool,
}

#[derive(Debug, Serialize)]
pub struct Response {
    pub items: Vec<Ranked>,
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Ranked {
    pub id: String,
    pub score: f64,
    /// The place is in the house that the query has the address of.
    pub at_address: bool,
}

/// Below this the texts share only some letters.
const RELEVANT: f64 = 0.45;

/// From here on a word of the query is meant by the word it is compared with.
const MEANT: f64 = 0.6;

/// From here on a name is the query, apart from the spelling.
const SAME: f64 = 0.99;

/// What a word in the address counts, compared with one in the name.
const ADDRESS: f64 = 0.9;

/// Up to here a place is at a landmark, in metres: a walk of a quarter of an hour.
pub const NEARBY: f64 = 1000.0;

/// What a word of a landmark counts less at the end of that walk. The nearest branch is the one that is meant.
const WALK: f64 = 0.15;

/// What an address or a name counts less when it says the place that is meant, but is further away. `Example Road` is in many towns,
/// and only one of them is `Example`.
const BEYOND: f64 = 0.2;

/// What another name counts, compared with the own one: it may be a former one, or that of the district. Little enough
/// that the palace still comes before the station of the same name.
const OTHER_NAME: f64 = 0.985;

pub fn rank(request: &Request) -> Response {
    let names: Vec<f64> = request.candidates.iter().map(|c| text_score(request, c)).collect();
    let addresses = address_scores(request, &names);
    let found = addresses.iter().any(|address| address.at_the_door);
    let mut items: Vec<(Ranked, f64, f64, bool)> = request
        .candidates
        .iter()
        .zip(names.iter().zip(addresses))
        .filter_map(|(c, (name, address))| {
            let text = match if address.value > 0.0 { address.value } else { *name } {
                // One that is also called so is the better answer: the opera to `opera`, and not every theatre.
                name if c.named => name.max(0.9 + 0.09 * name),
                name => name.max(kind_score(request, c)),
            };
            if !request.query.is_empty() && text < RELEVANT {
                return None;
            }
            let near = c.metres.map_or(0.0, |m| 1.0 / (1.0 + m / 1500.0));
            let score = if request.query.is_empty() {
                // Nearby places in walking distance compete by prominence, further ones by distance.
                0.35 * c.prominence + 0.65 * near
            } else {
                // Fame makes up for no word that is missing: the station is no answer to `Example Books Station Road`.
                text * (0.7 + 0.2 * c.prominence) + 0.1 * near
            };
            // Who asks for a house wants what is in it, or what is called like its address. The town and the number tell those apart,
            // and not how well a place is known.
            let house = match address {
                _ if found && *name >= SAME => 1.0,
                Score { value, at_the_door: true } => value,
                _ => 0.0,
            };
            let round = |score: f64| (score * 10_000.0).round() / 10_000.0;
            let ranked = Ranked { id: c.id.clone(), score: round(score), at_address: address.at_the_door };
            Some((ranked, round(house), c.metres.unwrap_or(0.0), c.doubtful))
        })
        .collect();
    items.sort_by(|(a, house_a, near_a, doubtful_a), (b, house_b, near_b, doubtful_b)| {
        let order = doubtful_a.cmp(doubtful_b).then(house_b.total_cmp(house_a)).then(b.score.total_cmp(&a.score));
        order.then(near_a.total_cmp(near_b)).then_with(|| a.id.cmp(&b.id))
    });
    items.truncate(request.limit);
    Response { items: items.into_iter().map(|(ranked, ..)| ranked).collect() }
}

/// How well each candidate is at the address that the query has.
fn address_scores(request: &Request, names: &[f64]) -> Vec<Score> {
    let Some(asked) = &request.address else {
        return vec![Score { value: 0.0, at_the_door: false }; names.len()];
    };
    let places: Vec<Found> =
        request.candidates.iter().map(|c| Found { street: &c.street, address: &c.address, names: &c.keys }).collect();
    // `Pubs AB1 2CD` and `Example Books AB1 2CD` are about some of the places there, and not about all.
    AskedAddress::new(asked).scores(&places, |there| request.kinds.is_empty() && there.iter().all(|i| names[*i] < MEANT))
}

fn text_score(request: &Request, candidate: &Candidate) -> f64 {
    // Most queries are one word, and an address never answers them.
    let address = if request.query.iter().any(|q| q.contains(' ')) { address_words(&candidate.address) } else { vec![] };
    let place = Whereabouts { address, landmarks: landmark_words(&request.landmarks, candidate) };
    let own = [fold(&candidate.name), transliterate(&candidate.name)];
    let scores = candidate.keys.iter().map(|key| {
        let score = request.query.iter().map(|q| compare(q, key, &place)).fold(0.0, f64::max);
        if candidate.name.is_empty() || own.contains(key) { score } else { OTHER_NAME * score }
    });
    scores.fold(0.0, f64::max)
}

/// How well the place is of a kind that the query asks for, and where it says. Its name says that as well as its address:
/// `Example Park` is one of the parks in `Example`.
fn kind_score(request: &Request, candidate: &Candidate) -> f64 {
    let kinds: Vec<&Kind> = candidate.kinds.iter().filter_map(|i| request.kinds.get(*i)).collect();
    if kinds.is_empty() {
        return 0.0;
    }
    let texts = [&candidate.address, &candidate.name].map(|text| address_words(text));
    let scores = kinds.into_iter().map(|kind| {
        let said = kind.address.as_ref().map_or(0.0, |asked| {
            let asked = fold(asked);
            ADDRESS * texts.iter().map(|words| said_by(&asked, words)).fold(0.0, f64::max)
        });
        let landmarks = request.landmarks.iter().filter(|l| kind.landmark.contains(&l.key));
        let metres = landmarks.map(|l| candidate.position.map_or(f64::INFINITY, |p| distance(p, l.position))).reduce(f64::min);
        match metres {
            None => said,
            Some(metres) if metres <= kind.metres => said.max(ADDRESS - WALK * metres / kind.metres),
            Some(_) => said - BEYOND,
        }
    });
    scores.fold(0.0, f64::max)
}

/// How many of the asked words are among these, or 0 when one that tells the place apart is missing.
fn said_by(asked: &str, words: &[String]) -> f64 {
    let (mut found, mut all) = (0.0, 0.0);
    for word in asked.split(' ') {
        let score = best(written_out(word), false, words.iter().map(String::as_str));
        if tells_apart(word) && score < MEANT {
            return 0.0;
        }
        found += word_weight(word) * score;
        all += word_weight(word);
    }
    found / all
}

/// The words in both spellings, and the whole as one word: `Example Straße` is also written `Examplestraße`.
fn address_words(address: &str) -> Vec<String> {
    let mut words = Vec::new();
    for key in [fold(address), transliterate(address)] {
        let written: Vec<&str> = key.split(' ').filter(|w| !w.is_empty()).map(written_out).collect();
        words.push(written.concat());
        words.extend(written.into_iter().map(String::from));
    }
    words.sort_unstable();
    words.dedup();
    words
}

/// The words of the landmarks, each with what it counts. An address with the whole name counts more than the nearest place:
/// many a station is called like its street, and then a branch in the street is meant. A part of the name counts nothing,
/// because `Example Bridge Road` is not at the `Muster Bridge`.
fn landmark_words<'a>(landmarks: &'a [Landmark], place: &Candidate) -> Vec<(&'a str, f64)> {
    let written = |text: &str| format!(" {} ", text.split(' ').map(written_out).collect::<Vec<_>>().join(" "));
    let addresses = [fold(&place.address), transliterate(&place.address)].map(|address| written(&address));
    let counts = |landmark: &Landmark| {
        if addresses.iter().any(|address| address.contains(&written(&landmark.key))) {
            return 1.0;
        }
        let metres = place.position.map_or(f64::INFINITY, |position| distance(position, landmark.position));
        if metres <= NEARBY { ADDRESS - WALK * metres / NEARBY } else { 0.0 }
    };
    landmarks.iter().map(|l| (l, counts(l))).flat_map(|(l, counts)| l.key.split(' ').map(move |word| (word, counts))).collect()
}

/// How well one of the words is the asked one, from 0 to 1.
fn best<'a>(asked: &str, last: bool, words: impl Iterator<Item = &'a str>) -> f64 {
    let scores = words.map(|w| {
        if w == asked {
            1.0
        } else if last && w.starts_with(asked) {
            0.85 // it may still be being typed
        } else if asked.len() >= 5 && w.contains(asked) || asked.len() >= 3 && w.ends_with(asked) {
            0.8 // compounds: Hauptbahnhof, Staatsoper
        } else {
            0.9 * similarity(asked, w)
        }
    });
    scores.fold(0.0, f64::max)
}

fn letters(text: &str) -> impl Iterator<Item = char> {
    let bare = ["the ", "der ", "die ", "das "].iter().find_map(|article| text.strip_prefix(article));
    bare.unwrap_or(text).chars().filter(|c| *c != ' ')
}

struct Asked {
    tells_apart: bool,
    weight: f64,
    in_name: f64,
    in_address: f64,
}

/// What says where a place is.
struct Whereabouts<'a> {
    address: Vec<String>,
    landmarks: Vec<(&'a str, f64)>,
}

impl Whereabouts<'_> {
    /// How well the place is where the word says.
    fn has(&self, word: &str, last: bool) -> f64 {
        let landmarks = self.landmarks.iter().filter(|(w, _)| *w == word).map(|(_, counts)| *counts);
        landmarks
            .reduce(f64::max)
            .unwrap_or_else(|| ADDRESS * best(written_out(word), last, self.address.iter().map(String::as_str)))
    }
}

fn compare(query: &str, key: &str, place: &Whereabouts) -> f64 {
    if query == key {
        return 1.0;
    }
    // Gaps are a matter of spelling, and so is the article: `Stephans Dom`, `The Globe`.
    if letters(query).eq(letters(key)) {
        return 0.99;
    }
    let last = query.split(' ').count() - 1;
    let mut asked: Vec<Asked> = query
        .split(' ')
        .enumerate()
        .map(|(i, word)| Asked {
            tells_apart: tells_apart(word),
            weight: word_weight(word),
            in_name: best(word, i == last, key.split(' ')),
            in_address: place.has(word, i == last),
        })
        .collect();
    // The name of the street or of the landmark has to be in the address: every other one is a `Street` too. And one word of the
    // query has to be in the name only. Otherwise the query is about the street, and not about everything in it.
    let says = |found: fn(&Asked) -> bool| asked.iter().any(|a| a.tells_apart && found(a));
    if !says(|a| a.in_address >= ADDRESS * MEANT) || !says(|a| a.in_name >= MEANT && a.in_address < ADDRESS * MEANT) {
        asked.iter_mut().for_each(|a| a.in_address = 0.0);
    }
    let sum = |value: fn(&Asked) -> f64| asked.iter().map(value).sum::<f64>();
    // `Café Example` asks for Example. Any other café is no answer.
    let covered = sum(|a| a.weight * a.in_name.max(a.in_address)) / sum(|a| a.weight);
    // `Stephansdom` is a better answer to `stephansdom` than `Stephansdom Apartments`.
    let of_the_name = sum(|a| if a.in_address > a.in_name { 0.0 } else { a.weight });
    let extra = (key.split(' ').map(word_weight).sum::<f64>() - of_the_name).max(0.0);
    let starts = if key.starts_with(query) { 0.05 } else { 0.0 };
    (covered * (0.85 + 0.1 / (1.0 + extra)) + starts).min(0.99)
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::text::{KeysRequest, keys};

    fn search(query: &str, places: &[(&str, f64, Option<f64>)]) -> Vec<String> {
        let to_keys = |text: &str| keys(&KeysRequest { texts: vec![text.into()] }).keys;
        let candidates = places
            .iter()
            .map(|(name, prominence, metres)| Candidate {
                id: (*name).into(),
                keys: to_keys(name),
                prominence: *prominence,
                metres: *metres,
                ..Default::default()
            })
            .collect();
        rank(&Request { query: to_keys(query), candidates, limit: 10, ..Default::default() })
            .items
            .into_iter()
            .map(|r| r.id)
            .collect()
    }

    #[test]
    fn the_exact_name_comes_first() {
        let places = [("Stephansdom Apartments", 0.6, None), ("Stephansdom", 0.9, None), ("Radio Stephansdom", 0.1, None)];
        assert_eq!(search("stephansdom", &places)[0], "Stephansdom");
        assert_eq!(search("Stefansdom", &places)[0], "Stephansdom");
        assert_eq!(search("steph", &places)[0], "Stephansdom");
    }

    #[test]
    fn a_doubtful_place_comes_last() {
        let place = |id: &str, name: &str, doubtful: bool| Candidate {
            id: id.into(),
            keys: keys(&KeysRequest { texts: vec![name.into()] }).keys,
            prominence: 0.5,
            doubtful,
            ..Default::default()
        };
        let candidates = vec![
            place("wrong", "Glasmuseum", true),
            place("shop", "Glasmuseum Shop", false),
            place("right", "Glasmuseum", false),
        ];
        let ranked = rank(&Request { query: vec!["glasmuseum".into()], candidates, limit: 10, ..Default::default() });
        assert_eq!(ranked.items.iter().map(|r| r.id.as_str()).collect::<Vec<_>>(), ["right", "shop", "wrong"]);
    }

    #[test]
    fn a_whole_word_beats_the_beginning_of_another() {
        let places = [("Staatsopernmuseum", 1.0, None), ("Wiener Staatsoper", 0.8, None), ("Freunde der Staatsoper", 0.1, None)];
        assert_eq!(search("staatsoper", &places), ["Wiener Staatsoper", "Staatsopernmuseum", "Freunde der Staatsoper"]);
        assert_eq!(search("staatsopernm", &places)[0], "Staatsopernmuseum");
    }

    #[test]
    fn spelling_does_not_matter() {
        for query in ["Schönbrunn", "Schoenbrunn", "schonbrunn", "SCHÖNBRUNN"] {
            assert_eq!(
                search(query, &[("Belvedere", 1.0, None), ("Schloss Schönbrunn", 0.9, None)]),
                ["Schloss Schönbrunn"],
                "{query}"
            );
        }
    }

    #[test]
    fn a_word_that_every_cafe_has_says_little() {
        let places = [("Café Savoy", 0.7, None), ("Hotel Example", 0.5, None), ("Café Example Garden", 0.1, None)];
        assert_eq!(search("cafe example", &places), ["Café Example Garden", "Hotel Example"]);
        assert_eq!(search("example wien", &places)[0], "Hotel Example");
    }

    #[test]
    fn a_name_beats_the_category() {
        let place = |id: &str, prominence, named| Candidate {
            id: id.into(),
            keys: keys(&KeysRequest { texts: vec![id.into()] }).keys,
            named,
            prominence,
            ..Default::default()
        };
        let candidates =
            vec![place("Theater am Ring", 0.8, true), place("Staatsoper", 0.8, true), place("Kooperation", 0.8, false)];
        let items = rank(&Request { query: vec!["oper".into()], candidates, limit: 10, ..Default::default() }).items;
        assert_eq!(items.iter().map(|i| i.id.as_str()).collect::<Vec<_>>(), ["Staatsoper", "Theater am Ring"]);
    }

    #[test]
    fn distance_orders_branches() {
        let places = [("McDonald's", 0.5, Some(3000.0)), ("McDonald’s", 0.5, Some(200.0))];
        assert_eq!(search("mcdonalds", &places)[0], "McDonald’s");
        assert_eq!(search("", &places)[0], "McDonald’s");
    }

    /// Places as name and address.
    fn search_in_streets(query: &str, places: &[(&str, &str)]) -> Vec<String> {
        let to_keys = |text: &str| keys(&KeysRequest { texts: vec![text.into()] }).keys;
        let candidates = places
            .iter()
            .map(|(name, address)| Candidate {
                id: format!("{name}, {address}"),
                keys: to_keys(name),
                address: (*address).into(),
                prominence: 0.5,
                ..Default::default()
            })
            .collect();
        rank(&Request { query: to_keys(query), candidates, limit: 10, ..Default::default() })
            .items
            .into_iter()
            .map(|r| r.id)
            .collect()
    }

    #[test]
    fn a_street_tells_branches_apart() {
        let places = [
            ("Example Books", "9 High Street W1 London"),
            ("Example Books", "20 Piccadilly W1J London"),
            ("Station (District and Piccadilly lines)", "King Street W6 London"),
        ];
        for query in ["example books piccadilly", "piccadilly example books", "example piccadily", "example w1j"] {
            assert_eq!(search_in_streets(query, &places)[0], "Example Books, 20 Piccadilly W1J London", "{query}");
        }
        for query in ["example high street", "example high st", "Example Books, 9 High St."] {
            assert_eq!(search_in_streets(query, &places)[0], "Example Books, 9 High Street W1 London", "{query}");
        }
    }

    #[test]
    fn another_street_is_no_answer() {
        let places = [("Muster Bakery", "90 High Street"), ("Muster Express", "55 Baker Street")];
        assert_eq!(search_in_streets("muster baker street", &places)[0], "Muster Express, 55 Baker Street");
    }

    #[test]
    fn a_street_has_many_spellings() {
        let places = [("Muster", "Ring 1 1010 Wien"), ("Muster", "Währinger Straße 12 1180 Wien")];
        for query in ["muster währinger straße", "muster waehringer str.", "muster währingerstraße 12", "muster 1180"] {
            assert_eq!(search_in_streets(query, &places)[0], "Muster, Währinger Straße 12 1180 Wien", "{query}");
        }
    }

    #[test]
    fn a_street_alone_does_not_ask_for_everything_in_it() {
        let places = [("Example Books", "20 Example Lane London"), ("Muster", "9 Example Lane London")];
        assert!(search_in_streets("lane london", &places).is_empty());
        assert!(!search_in_streets("example lane", &places).contains(&"Muster, 9 Example Lane London".to_string()));
        let places = [("Piccadilly Theatre", "Denman Street London"), ("Example Books", "20 Piccadilly London")];
        assert_eq!(search_in_streets("piccadilly", &places), ["Piccadilly Theatre, Denman Street London"]);
    }

    /// Places as name, street and the rest of the address.
    fn search_at(query: &str, places: &[(&str, &str, &str)]) -> Vec<String> {
        let to_keys = |text: &str| keys(&KeysRequest { texts: vec![text.into()] }).keys;
        let candidates = places
            .iter()
            .map(|(name, street, rest)| Candidate {
                id: (*name).into(),
                keys: to_keys(name),
                name: (*name).into(),
                address: format!("{street} {rest}"),
                street: (*street).into(),
                prominence: 0.5,
                ..Default::default()
            })
            .collect();
        let request = Request { query: to_keys(query), address: Some(query.into()), candidates, limit: 10, ..Default::default() };
        rank(&request).items.into_iter().map(|r| r.id).collect()
    }

    #[test]
    fn an_address_asks_for_what_is_there() {
        let places = [
            ("Exampleton Muster Street", "", "Exampleton"),
            ("Muster", "4 Exampleton Street", "AB1 2CD Exampleton"),
            ("Beispiel", "9 Exampleton Street", "AB1 2CD Exampleton"),
        ];
        assert_eq!(search_at("4 Exampleton St, Somewhere, Exampleton AB1 2CD, UK", &places), ["Muster"]);
        assert_eq!(search_at("4 Exampleton Street", &places)[0], "Muster");
        assert_eq!(search_at("ab1 2cd", &places), ["Beispiel", "Muster"]);
    }

    #[test]
    fn a_name_tells_those_at_an_address_apart() {
        let places = [("Muster", "7 High Street", "AB1 2CD Town"), ("Example Books", "7 High Street", "AB1 2CD Town")];
        assert_eq!(search_at("Example Books, 7 High Street, Town AB1 2CD", &places)[0], "Example Books");
        assert_eq!(search_at("Example Books AB1 2CD", &places), ["Example Books"]);
    }

    #[test]
    fn who_asks_for_a_house_wants_what_is_in_it() {
        let street = "7 Exampleton Street";
        // The words of an address in a name say nothing, wherever the place is.
        let places = [
            ("Street Video", street, "XY9 8ZZ Elsewhere"),
            ("Exampleton Cafe", "7a Exampleton Street", "XY9 8ZZ Elsewhere"),
            ("24/7 Tyres Exampleton Street Brothers", "10 Muster Road", "AB1 2CD Exampleton"),
            ("Muster", street, "AB1 2CD Exampleton"),
        ];
        assert_eq!(search_at("7 Exampleton Street, Exampleton", &places)[..2], ["Muster", "Street Video"]);
        assert_eq!(search_at("7 Exampleton Street", &places)[2..], ["Exampleton Cafe", "24/7 Tyres Exampleton Street Brothers"]);
        assert_eq!(search_at("Exampleton Street Brothers", &places)[0], "24/7 Tyres Exampleton Street Brothers");
        let places = [("Muster", street, "AB1 2CD Exampleton"), ("7 Exampleton Street", "", "AB1 2CD Exampleton")];
        assert_eq!(search_at("7 Exampleton Street", &places), ["7 Exampleton Street", "Muster"]);
    }

    #[test]
    fn a_place_can_be_called_like_its_house() {
        let places = [
            ("7b Muster Street", "Muster Street", "Town"),
            ("Example Books", "7 Muster Street", "Town"),
            ("Number 7b Muster Street", "9 Other Road", "Town"),
        ];
        assert_eq!(
            search_at("7b Muster Street, Town", &places),
            ["7b Muster Street", "Example Books", "Number 7b Muster Street"]
        );
    }

    #[test]
    fn fame_makes_up_for_no_other_house() {
        let place = |id: &str, street: &str, town: &str, prominence: f64| Candidate {
            id: id.into(),
            keys: vec![id.into()],
            name: id.into(),
            address: format!("{street} {town}"),
            street: street.into(),
            prominence,
            ..Default::default()
        };
        let candidates = vec![
            place("famous", "7 Muster Street", "Elsewhere", 1.0),
            place("neighbour", "7a Muster Street", "Town", 1.0),
            place("meant", "7 Muster Street", "Town", 0.0),
            place("other", "9 Muster Street", "Town", 1.0),
        ];
        let text = "7 Muster Street, Town";
        let request = Request {
            query: vec!["7 muster street town".into()],
            address: Some(text.into()),
            candidates,
            limit: 10,
            ..Default::default()
        };
        let items = rank(&request).items;
        let at: Vec<&str> = items.iter().filter(|i| i.at_address).map(|i| i.id.as_str()).collect();
        assert_eq!(at, ["meant", "neighbour", "famous"]);
    }

    #[test]
    fn a_gap_is_a_matter_of_spelling() {
        let places = [("Dom Museum", "Stephansplatz 6 1010 Wien"), ("Stephansdom", "Stephansplatz 3 1010 Wien")];
        assert_eq!(search_in_streets("stephans dom", &places)[0], "Stephansdom, Stephansplatz 3 1010 Wien");
    }

    #[test]
    fn an_article_is_a_matter_of_spelling() {
        let places = [("The Example", 0.5, None), ("Example Theatre", 0.55, None)];
        assert_eq!(search("example", &places)[0], "The Example");
        assert_eq!(search("the example", &[("Example", 0.5, None), ("The Example Theatre", 0.55, None)])[0], "Example");
    }

    #[test]
    fn a_shop_in_the_street_beats_a_station_called_like_it() {
        let place = |id: &str, address: &str, prominence| Candidate {
            id: id.into(),
            keys: keys(&KeysRequest { texts: vec![id.into()] }).keys,
            address: address.into(),
            prominence,
            ..Default::default()
        };
        let candidates = vec![place("Example Street-Opera", "", 0.8), place("Muster Pharmacy", "9 Example Street", 0.3)];
        let items =
            rank(&Request { query: vec!["pharmacy example street".into()], candidates, limit: 10, ..Default::default() }).items;
        assert_eq!(items[0].id, "Muster Pharmacy");
    }

    #[test]
    fn fame_makes_up_for_no_missing_word() {
        let place = |id: &str, address: &str, prominence| Candidate {
            id: id.into(),
            keys: keys(&KeysRequest { texts: vec![id.into()] }).keys,
            name: id.into(),
            address: address.into(),
            prominence,
            ..Default::default()
        };
        let candidates = vec![place("Garden Court Road", "", 1.0), place("Muster", "9 Garden Court Road", 0.2)];
        let items =
            rank(&Request { query: vec!["muster garden court road".into()], candidates, limit: 10, ..Default::default() }).items;
        assert_eq!(items[0].id, "Muster");
    }

    #[test]
    fn the_own_name_counts_more_than_another_one() {
        let place = |names: &[&str], prominence| Candidate {
            id: names[0].into(),
            keys: keys(&KeysRequest { texts: names.iter().map(|n| (*n).into()).collect() }).keys,
            name: names[0].into(),
            prominence,
            ..Default::default()
        };
        let order = |palace: f64| {
            let candidates = vec![place(&["Example Palace", "Example"], palace), place(&["Example"], 0.8)];
            let items = rank(&Request { query: vec!["example".into()], candidates, limit: 10, ..Default::default() }).items;
            items.into_iter().map(|i| i.id).collect::<Vec<_>>()
        };
        assert_eq!(order(0.84), ["Example", "Example Palace"]);
        // One that is much better known is still meant.
        assert_eq!(order(0.9), ["Example Palace", "Example"]);
    }

    #[test]
    fn the_name_counts_more_than_the_street() {
        let places = [("Example", "20 Garden Road"), ("Example Garden", "9 High Street")];
        assert_eq!(search_in_streets("example garden", &places)[0], "Example Garden, 9 High Street");
    }

    #[test]
    fn a_landmark_tells_branches_apart() {
        let at = |lat: f64| Position { lat, lon: 0.0 };
        let place = |id: &str, name: &str, lat: f64| Candidate {
            id: id.into(),
            keys: keys(&KeysRequest { texts: vec![name.into()] }).keys,
            prominence: 0.5,
            position: Some(at(lat)),
            ..Default::default()
        };
        let search = |query: &str, landmarks: &[(&str, f64)]| {
            let candidates = vec![
                place("far", "Example Books", 51.6),
                place("in walking distance", "Example Books", 51.506),
                place("next to it", "Example Books", 51.501),
                place("landmark", "Muster Tower", 51.5),
                place("another shop", "Beispiel", 51.5),
                place("named like it", "Muster Tower Café", 51.6),
            ];
            let landmarks = landmarks.iter().map(|(key, lat)| Landmark { key: (*key).into(), position: at(*lat) }).collect();
            let items =
                rank(&Request { query: vec![query.into()], landmarks, candidates, limit: 10, ..Default::default() }).items;
            items.into_iter().map(|i| i.id).collect::<Vec<_>>()
        };
        for query in ["example books muster tower", "muster tower example books"] {
            let found = search(query, &[("muster tower", 51.5)]);
            assert_eq!(found[..2], ["next to it", "in walking distance"], "{query}");
            assert!(!found.contains(&"another shop".into()));
        }
        // The question is about the landmark, and not about everything around it.
        assert_eq!(search("muster tower", &[("muster tower", 51.5)]), ["landmark", "named like it"]);
        assert_eq!(search("muster tower cafe", &[("muster tower", 51.5)])[0], "named like it");
    }

    #[test]
    fn a_kind_is_asked_for_in_a_district() {
        let place = |id: &str, address: &str, lat: f64, kinds: &[usize]| Candidate {
            id: id.into(),
            keys: keys(&KeysRequest { texts: vec![id.into()] }).keys,
            name: id.into(),
            address: address.into(),
            position: Some(Position { lat, lon: 0.0 }),
            kinds: kinds.to_vec(),
            prominence: 0.5,
            ..Default::default()
        };
        let search = |landmarks: &[&str], address: Option<&str>, metres: f64| {
            let candidates = vec![
                place("The Lion", "9 Side Lane", 51.508, &[0]),
                place("The Swan", "", 51.501, &[0]),
                place("Old Muster", "", 51.507, &[0]),
                place("The Crown", "20 Muster Road", 51.6, &[0]),
                place("The Bell", "9 Side Lane", 51.6, &[0]),
                place("Muster Pubs", "", 51.7, &[]),
                place("Beispiel", "20 Muster Road", 51.501, &[]),
            ];
            let landmarks =
                landmarks.iter().map(|key| Landmark { key: (*key).into(), position: Position { lat: 51.5, lon: 0.0 } }).collect();
            let kinds = vec![Kind { address: address.map(String::from), landmark: vec!["muster".into()], metres }];
            let items = rank(&Request {
                query: vec!["pubs muster".into()],
                landmarks,
                kinds,
                candidates,
                limit: 10,
                ..Default::default()
            })
            .items;
            items.into_iter().map(|i| i.id).collect::<Vec<_>>()
        };
        // What is called like the question comes first, then what says the district, and then the nearest. A road of the same
        // name is somewhere else.
        assert_eq!(
            search(&["muster"], Some("Muster"), NEARBY),
            ["Muster Pubs", "Old Muster", "The Swan", "The Lion", "The Crown"]
        );
        // Nobody knows the district, so the addresses say it.
        assert_eq!(search(&[], Some("Muster"), NEARBY), ["Muster Pubs", "Old Muster", "The Crown"]);
        // A whole city has everything around its middle.
        assert_eq!(
            search(&["muster"], None, 20_000.0),
            ["Muster Pubs", "The Swan", "Old Muster", "The Lion", "The Bell", "The Crown"]
        );
    }

    #[test]
    fn a_branch_in_the_street_beats_the_one_next_to_its_station() {
        let place = |id: &str, address: &str, lat: f64| Candidate {
            id: id.into(),
            keys: vec!["example books".into()],
            address: address.into(),
            prominence: 0.5,
            position: Some(Position { lat, lon: 0.0 }),
            ..Default::default()
        };
        let first = |query: &str, key: &str, street: &str| {
            let candidates = vec![place("station", "9 Side Lane London", 51.5), place("street", street, 51.506)];
            let landmarks = vec![Landmark { key: key.into(), position: Position { lat: 51.5, lon: 0.0 } }];
            rank(&Request { query: vec![query.into()], landmarks, candidates, limit: 10, ..Default::default() }).items[0]
                .id
                .clone()
        };
        assert_eq!(first("example books muster street", "muster street", "20 Muster St. London"), "street");
        // One word in common is another street, and so are two that do not belong together.
        assert_eq!(first("example books muster bridge", "muster bridge", "20 Beispiel Bridge Road London"), "station");
        assert_eq!(first("example books london bridge", "london bridge", "20 Beispiel Bridge Road London"), "station");
    }

    #[test]
    fn unrelated_names_drop_out() {
        assert!(search("stephansdom", &[("Staatsoper", 1.0, Some(0.0))]).is_empty());
    }
}
