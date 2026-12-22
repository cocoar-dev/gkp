//! Orders the candidates of a search. The host selects them from its index, whatever that is.
use crate::text::{similarity, word_weight};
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

pub fn rank(request: &Request) -> Response {
    let mut items: Vec<(Ranked, f64)> = request
        .candidates
        .iter()
        .filter_map(|c| {
            let text = match text_score(&request.query, &c.keys) {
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
                0.7 * text + 0.2 * c.prominence + 0.1 * near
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

fn text_score(queries: &[String], keys: &[String]) -> f64 {
    let pairs = queries.iter().flat_map(|q| keys.iter().map(move |k| (q, k)));
    pairs.map(|(q, k)| compare(q, k)).fold(0.0, f64::max)
}

fn compare(query: &str, key: &str) -> f64 {
    if query == key {
        return 1.0;
    }
    let words: Vec<&str> = key.split(' ').collect();
    let asked: Vec<&str> = query.split(' ').collect();
    let weight = |words: &[&str]| words.iter().map(|w| word_weight(w)).sum::<f64>();
    // The last word may still be being typed. When it is a whole word somewhere, that is the better answer.
    let word_score = |(i, word): (usize, &&str)| {
        let best = words.iter().map(|w| {
            if w == word {
                1.0
            } else if i + 1 == asked.len() && w.starts_with(*word) {
                0.85
            } else if word.len() >= 5 && w.contains(*word) || word.len() >= 3 && w.ends_with(*word) {
                0.8 // compounds: Hauptbahnhof, Staatsoper
            } else {
                0.9 * similarity(word, w)
            }
        });
        word_weight(word) * best.fold(0.0, f64::max)
    };
    // `Café Example` asks for Example. Any other café is no answer.
    let covered = asked.iter().enumerate().map(word_score).sum::<f64>() / weight(&asked);
    // `Stephansdom` is a better answer to `stephansdom` than `Stephansdom Apartments`.
    let extra = (weight(&words) - weight(&asked)).max(0.0);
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

    #[test]
    fn unrelated_names_drop_out() {
        assert!(search("stephansdom", &[("Staatsoper", 1.0, Some(0.0))]).is_empty());
    }
}
