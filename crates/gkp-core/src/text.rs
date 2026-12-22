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
    "kirche",
    "church",
    "friedhof",
    "cemetery",
    "bahnhof",
    "haltestelle",
    "station",
    "u",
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

/// The weight of a word that only says in which city a place is.
pub const CITY: f64 = 0.1;

/// How much a folded word of a name says about which place it is, from 0 to 1.
pub fn word_weight(word: &str) -> f64 {
    match word {
        "wien" | "wiener" | "vienna" | "viennese" | "london" => CITY,
        w if GENERIC.contains(&w) => 0.3,
        _ => 1.0,
    }
}

/// How much two folded texts share, from 0 to 1, by three-letter groups. Forgives typing errors.
pub fn similarity(a: &str, b: &str) -> f64 {
    if a == b && !a.is_empty() {
        return 1.0;
    }
    trigrams(a).similarity(&trigrams(b), 0.0)
}

/// The three-letter groups of a folded text, for a text that is compared more than once.
#[derive(Debug)]
pub struct Trigrams {
    /// Sorted.
    groups: Vec<u64>,
    /// One bit for each group, several groups share one. Without a common bit there is no common group.
    mask: u64,
}

impl Trigrams {
    pub fn mask(&self) -> u64 {
        self.mask
    }

    /// As [`similarity`] of both texts, or 0 below `least`. Most texts have too little in common to count at all.
    pub fn similarity(&self, other: &Trigrams, least: f64) -> f64 {
        let (left, right) = (&self.groups, &other.groups);
        let most = 2.0 * left.len().min(right.len()) as f64 / (left.len() + right.len()) as f64;
        if self.mask & other.mask == 0 || most < least {
            return 0.0;
        }
        let (mut i, mut k, mut shared) = (0, 0, 0);
        while i < left.len() && k < right.len() {
            match left[i].cmp(&right[k]) {
                std::cmp::Ordering::Less => i += 1,
                std::cmp::Ordering::Greater => k += 1,
                std::cmp::Ordering::Equal => (i, k, shared) = (i + 1, k + 1, shared + 1),
            }
        }
        let share = 2.0 * f64::from(shared) / (left.len() + right.len()) as f64;
        if share < least { 0.0 } else { share }
    }
}

pub fn trigrams(text: &str) -> Trigrams {
    let mut groups = Vec::with_capacity(text.len() + 2);
    for word in text.split(' ').filter(|w| !w.is_empty()) {
        // A character has at most 21 bits, so three of them fit into one number.
        let mut group = u64::from(' ') << 21 | u64::from(' ');
        for c in word.chars().chain([' ']) {
            group = (group << 21 | u64::from(c)) & ((1 << 63) - 1);
            groups.push(group);
        }
    }
    groups.sort_unstable();
    groups.dedup();
    // The multiplication spreads the bits, and the highest six choose one of 64.
    let mask = groups.iter().fold(0, |mask, g| mask | 1 << (g.wrapping_mul(0x9E37_79B9_7F4A_7C15) >> 58));
    Trigrams { groups, mask }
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
