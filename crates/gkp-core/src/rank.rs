//! Orders the candidates of a search. The host selects them from its index, whatever that is.
use crate::text::{fold, similarity, tells_apart, transliterate, word_weight, written_out};
use serde::{Deserialize, Serialize};

#[derive(Debug, Deserialize)]
pub struct Request {
    /// Every key of the query text, see [`crate::text::keys`]. Empty when only the area matters.
    pub query: Vec<String>,
    pub candidates: Vec<Candidate>,
    pub limit: usize,
}

#[derive(Debug, Deserialize)]
pub struct Candidate {
    pub id: String,
    pub keys: Vec<String>,
    /// What the place is called first. The other keys are from its other names. Without it all count the same.
    #[serde(default)]
    pub name: String,
    /// Street, postcode and town as the place has them. They tell apart what has the same name.
    #[serde(default)]
    pub address: String,
    /// The query is the name of its category: every museum is an answer to `museum`.
    #[serde(default)]
    pub named: bool,
    /// How likely a traveller looks for such a place at all, from 0 to 1.
    #[serde(default)]
    pub prominence: f64,
    /// Distance to the point of interest, when there is one.
    #[serde(default)]
    pub metres: Option<f64>,
}

#[derive(Debug, Serialize)]
pub struct Response {
    pub items: Vec<Ranked>,
}

#[derive(Debug, Serialize)]
pub struct Ranked {
    pub id: String,
    pub score: f64,
}

/// Below this the texts share only some letters.
const RELEVANT: f64 = 0.45;

/// From here on a word of the query is meant by the word it is compared with.
const MEANT: f64 = 0.6;

/// What a word in the address counts, compared with one in the name.
const ADDRESS: f64 = 0.9;

/// What another name counts, compared with the own one: it may be a former one, or that of the district. Little enough
/// that the palace still comes before the station of the same name.
const OTHER_NAME: f64 = 0.985;

pub fn rank(request: &Request) -> Response {
    let mut items: Vec<(Ranked, f64)> = request
        .candidates
        .iter()
        .filter_map(|c| {
            let text = match text_score(&request.query, c) {
                // One that is also called so is the better answer: the opera to `opera`, and not every theatre.
                name if c.named => name.max(0.9 + 0.09 * name),
                name => name,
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
            Some((Ranked { id: c.id.clone(), score: (score * 10_000.0).round() / 10_000.0 }, c.metres.unwrap_or(0.0)))
        })
        .collect();
    items.sort_by(|(a, near_a), (b, near_b)| {
        b.score.total_cmp(&a.score).then(near_a.total_cmp(near_b)).then_with(|| a.id.cmp(&b.id))
    });
    items.truncate(request.limit);
    Response { items: items.into_iter().map(|(ranked, _)| ranked).collect() }
}

fn text_score(queries: &[String], candidate: &Candidate) -> f64 {
    // Most queries are one word, and an address never answers them.
    let address = if queries.iter().any(|q| q.contains(' ')) { address_words(&candidate.address) } else { vec![] };
    let own = [fold(&candidate.name), transliterate(&candidate.name)];
    let scores = candidate.keys.iter().map(|key| {
        let score = queries.iter().map(|q| compare(q, key, &address)).fold(0.0, f64::max);
        if candidate.name.is_empty() || own.contains(key) { score } else { OTHER_NAME * score }
    });
    scores.fold(0.0, f64::max)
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

fn compare(query: &str, key: &str, address: &[String]) -> f64 {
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
            in_address: ADDRESS * best(written_out(word), i == last, address.iter().map(String::as_str)),
        })
        .collect();
    // The name of the street has to be in the address: every other one is a `Street` too. And one word of the query has to be
    // in the name only. Otherwise the query is about the street, and not about everything in it.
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
                name: String::new(),
                address: String::new(),
                named: false,
                prominence: *prominence,
                metres: *metres,
            })
            .collect();
        rank(&Request { query: to_keys(query), candidates, limit: 10 }).items.into_iter().map(|r| r.id).collect()
    }

    #[test]
    fn the_exact_name_comes_first() {
        let places = [("Stephansdom Apartments", 0.6, None), ("Stephansdom", 0.9, None), ("Radio Stephansdom", 0.1, None)];
        assert_eq!(search("stephansdom", &places)[0], "Stephansdom");
        assert_eq!(search("Stefansdom", &places)[0], "Stephansdom");
        assert_eq!(search("steph", &places)[0], "Stephansdom");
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
            name: String::new(),
            address: String::new(),
            named,
            prominence,
            metres: None,
        };
        let candidates =
            vec![place("Theater am Ring", 0.8, true), place("Staatsoper", 0.8, true), place("Kooperation", 0.8, false)];
        let items = rank(&Request { query: vec!["oper".into()], candidates, limit: 10 }).items;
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
                name: String::new(),
                address: (*address).into(),
                named: false,
                prominence: 0.5,
                metres: None,
            })
            .collect();
        rank(&Request { query: to_keys(query), candidates, limit: 10 }).items.into_iter().map(|r| r.id).collect()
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
            name: String::new(),
            address: address.into(),
            named: false,
            prominence,
            metres: None,
        };
        let candidates = vec![place("Example Street-Opera", "", 0.8), place("Muster Pharmacy", "9 Example Street", 0.3)];
        let items = rank(&Request { query: vec!["pharmacy example street".into()], candidates, limit: 10 }).items;
        assert_eq!(items[0].id, "Muster Pharmacy");
    }

    #[test]
    fn fame_makes_up_for_no_missing_word() {
        let place = |id: &str, address: &str, prominence| Candidate {
            id: id.into(),
            keys: keys(&KeysRequest { texts: vec![id.into()] }).keys,
            name: id.into(),
            address: address.into(),
            named: false,
            prominence,
            metres: None,
        };
        let candidates = vec![place("Garden Court Road", "", 1.0), place("Muster", "9 Garden Court Road", 0.2)];
        let items = rank(&Request { query: vec!["muster garden court road".into()], candidates, limit: 10 }).items;
        assert_eq!(items[0].id, "Muster");
    }

    #[test]
    fn the_own_name_counts_more_than_another_one() {
        let place = |names: &[&str], prominence| Candidate {
            id: names[0].into(),
            keys: keys(&KeysRequest { texts: names.iter().map(|n| (*n).into()).collect() }).keys,
            name: names[0].into(),
            address: String::new(),
            named: false,
            prominence,
            metres: None,
        };
        let order = |palace: f64| {
            let candidates = vec![place(&["Example Palace", "Example"], palace), place(&["Example"], 0.8)];
            let items = rank(&Request { query: vec!["example".into()], candidates, limit: 10 }).items;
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
    fn unrelated_names_drop_out() {
        assert!(search("stephansdom", &[("Staatsoper", 1.0, Some(0.0))]).is_empty());
    }
}
