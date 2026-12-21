//! Search keys. The same function serves indexing and queries, so both always agree on what a letter is.
use serde::{Deserialize, Serialize};
use unicode_normalization::{UnicodeNormalization, char::is_combining_mark};

#[derive(Deserialize)]
pub struct KeysRequest {
    #[serde(default)]
    pub texts: Vec<String>,
}

#[derive(Debug, PartialEq, Serialize)]
pub struct Keys {
    /// Every distinct spelling key of the texts, the first text first.
    pub keys: Vec<String>,
}

pub fn keys(request: &KeysRequest) -> Keys {
    let mut keys: Vec<String> = Vec::new();
    for text in &request.texts {
        for key in [fold(text), transliterate(text)] {
            if !key.is_empty() && !keys.contains(&key) {
                keys.push(key);
            }
        }
    }
    Keys { keys }
}

/// Lower case without accents and punctuation: `Café Schönbrunn` gives `cafe schonbrunn`.
pub fn fold(text: &str) -> String {
    write_key(text, |_| None)
}

/// As [`fold`], with umlauts written out: `Schönbrunn` gives `schoenbrunn`.
pub fn transliterate(text: &str) -> String {
    write_key(text, |c| match c {
        'ä' => Some("ae"),
        'ö' => Some("oe"),
        'ü' => Some("ue"),
        'å' => Some("aa"),
        'ø' => Some("oe"),
        _ => None,
    })
}

fn write_key(text: &str, special: impl Fn(char) -> Option<&'static str>) -> String {
    let mut key = String::with_capacity(text.len());
    let mut gap = false;
    // Composed first, so that an umlaut typed as letter and accent is seen as one character.
    for c in text.nfkc().flat_map(char::to_lowercase) {
        if matches!(c, '\'' | '’' | '‘' | '`' | '´') {
            continue; // McDonald's and McDonalds are the same word
        }
        let word = special(c).or_else(|| letter(c));
        if word.is_none() && is_combining_mark(c) {
            continue;
        }
        if word.is_none() && !c.is_alphanumeric() {
            gap = true;
            continue;
        }
        if gap && !key.is_empty() {
            key.push(' ');
        }
        gap = false;
        match word {
            Some(word) => key.push_str(word),
            None => key.extend(std::iter::once(c).nfkd().filter(|c| !is_combining_mark(*c))),
        }
    }
    key
}

/// Letters that Unicode does not take apart.
fn letter(c: char) -> Option<&'static str> {
    Some(match c {
        'ß' => "ss",
        'æ' => "ae",
        'œ' => "oe",
        'ø' => "o",
        'ł' => "l",
        'đ' | 'ð' => "d",
        'þ' => "th",
        'ı' => "i",
        '&' => "and",
        _ => return None,
    })
}

/// How much two folded texts share, from 0 to 1, by three-letter groups. Forgives typing errors.
pub fn similarity(a: &str, b: &str) -> f64 {
    if a.is_empty() || b.is_empty() {
        return 0.0;
    }
    if a == b {
        return 1.0;
    }
    let (left, right) = (trigrams(a), trigrams(b));
    let shared = left.iter().filter(|t| right.binary_search(t).is_ok()).count();
    2.0 * shared as f64 / (left.len() + right.len()) as f64
}

fn trigrams(text: &str) -> Vec<[char; 3]> {
    let mut all = Vec::new();
    for word in text.split(' ') {
        let padded: Vec<char> = "  ".chars().chain(word.chars()).chain(std::iter::once(' ')).collect();
        all.extend(padded.windows(3).map(|w| [w[0], w[1], w[2]]));
    }
    all.sort_unstable();
    all.dedup();
    all
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn folds_spellings_to_one_key() {
        for (text, key) in [
            ("Café Central", "cafe central"),
            ("CAFE  CENTRAL", "cafe central"),
            ("Schönbrunn", "schonbrunn"),
            ("Scho\u{308}nbrunn", "schonbrunn"),
            ("McDonald’s", "mcdonalds"),
            ("McDonald's", "mcdonalds"),
            ("Mariahilfer Straße 12/3", "mariahilfer strasse 12 3"),
            ("Łódź", "lodz"),
            ("Do & Co", "do and co"),
            ("  –  ", ""),
            ("東京タワー", "東京タワー"),
        ] {
            assert_eq!(fold(text), key, "{text}");
        }
    }

    #[test]
    fn writes_umlauts_out() {
        assert_eq!(transliterate("Schönbrunn"), "schoenbrunn");
        assert_eq!(transliterate("U\u{308}bersee"), "uebersee");
        assert_eq!(transliterate("Smørrebrød"), "smoerrebroed");
    }

    #[test]
    fn keeps_each_key_once() {
        let request = KeysRequest { texts: vec!["Schönbrunn".into(), "Schoenbrunn".into(), "Zoo".into(), "".into()] };
        assert_eq!(keys(&request).keys, ["schonbrunn", "schoenbrunn", "zoo"]);
    }

    #[test]
    fn similarity_forgives_a_typing_error() {
        assert_eq!(similarity("stephansdom", "stephansdom"), 1.0);
        assert!(similarity("stefansdom", "stephansdom") > 0.55);
        assert!(similarity("stephansdom", "staatsoper") < 0.3);
        assert_eq!(similarity("", ""), 0.0);
    }
}
