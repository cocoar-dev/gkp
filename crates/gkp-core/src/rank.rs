//! Orders the candidates of a search. The host selects them from its index, whatever that is.
use crate::text::similarity;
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
            let text = if request.query.is_empty() { 0.0 } else { text_score(&request.query, &c.keys) };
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
    // The last word may still be being typed.
    let word_score = |(i, word): (usize, &&str)| {
        let best = words.iter().map(|w| {
            if w == word {
                1.0
            } else if i + 1 == asked.len() && w.starts_with(*word) {
                0.95
            } else if word.len() >= 5 && w.contains(*word) {
                0.8 // compounds: Hauptbahnhof
            } else {
                0.9 * similarity(word, w)
            }
        });
        best.fold(0.0, f64::max)
    };
    let covered = asked.iter().enumerate().map(word_score).sum::<f64>() / asked.len() as f64;
    // `Stephansdom` is a better answer to `stephansdom` than `Stephansdom Apartments`.
    let extra = words.len().saturating_sub(asked.len()) as f64;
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
