//! Search keys. The same function serves indexing and queries, so both always agree on what a letter is.
use crate::address::{self, Lookup};
use crate::rank::NEARBY;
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
    Keys { keys: keys_of(&request.texts) }
}

pub fn keys_of(texts: &[String]) -> Vec<String> {
    let mut keys: Vec<String> = Vec::new();
    for text in texts {
        for key in [fold(text), transliterate(text)] {
            if !key.is_empty() && !keys.contains(&key) {
                keys.push(key);
            }
        }
    }
    keys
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

/// Words that only connect others.
const CONNECTING: &[&str] =
    &["the", "der", "die", "das", "am", "an", "im", "in", "bei", "beim", "zum", "zur", "at", "of", "and", "und", "by"];

/// Words that say what or where a place is, not which one.
const GENERIC: &[&str] = &[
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
        w if GENERIC.contains(&w) || connects(w) => 0.3,
        _ => 1.0,
    }
}

/// Whether something has to follow a folded word: `Museum of`.
pub fn connects(word: &str) -> bool {
    CONNECTING.contains(&word)
}

/// The common ways to abbreviate a street.
pub fn written_out(word: &str) -> &str {
    match word {
        "str" | "st" | "street" => "strasse",
        "g" => "gasse",
        "pl" | "place" => "platz",
        "rd" => "road",
        "av" | "ave" => "avenue",
        "ln" => "lane",
        "dr" => "drive",
        "ct" => "court",
        "cl" => "close",
        "cres" => "crescent",
        "sq" => "square",
        "gdns" => "gardens",
        "grn" => "green",
        "hl" => "hill",
        "pde" => "parade",
        "ter" | "terr" => "terrace",
        "n" => "north",
        "e" => "east",
        "s" => "south",
        "w" => "west",
        word => word,
    }
}

/// Whether a folded word only says what kind of street it is: `Straße`, `Rd`.
pub fn is_kind_of_street(word: &str) -> bool {
    matches!(
        written_out(word),
        "strasse" | "gasse" | "platz" | "road" | "avenue" | "lane" | "drive" | "court" | "close" | "crescent" | "square"
    )
}

/// Whether a folded word can say which place or which street is meant. `Straße` cannot, nor can the number of a house.
pub fn tells_apart(word: &str) -> bool {
    let number_of_a_house = word.len() < 4 && word.starts_with(|c: char| c.is_ascii_digit());
    word_weight(word) >= 1.0 && !is_kind_of_street(word) && !number_of_a_house
}

#[derive(Deserialize)]
pub struct QueryRequest {
    pub text: String,
    /// The share of the three-letter groups of a text that the index looks for in a candidate.
    pub similar: f64,
}

/// What to ask an index for to get the candidates of a query. Their order follows from the whole texts.
#[derive(Debug, PartialEq, Serialize)]
pub struct Query {
    /// One for each key of the text.
    pub names: Vec<Asked>,
    pub splits: Vec<Split>,
    pub kinds: Vec<KindSplit>,
    /// When the text has the number of a house or a postcode of a few.
    pub address: Option<Lookup>,
    pub landmarks: Landmarks,
}

#[derive(Debug, PartialEq, Serialize)]
pub struct Asked {
    pub text: String,
    /// What the index looks for: everything similar to this.
    pub lookup: String,
}

/// A text as the name of a place and its address.
#[derive(Debug, PartialEq, Serialize)]
pub struct Split {
    /// A key, as names have them.
    pub name: Asked,
    /// As it was written, the way a place has its address.
    pub address: Asked,
    /// The keys of a landmark, when the address is one: `Example Books Trafalgar Square`.
    pub landmark: Vec<String>,
}

/// A text as a kind of place and where to look for it: `pubs in Example Town`, `Example Street hotels`.
#[derive(Debug, PartialEq, Serialize)]
pub struct KindSplit {
    /// The keys of the kind. Only the host knows which ones there are, so most splits are none.
    pub kind: Vec<String>,
    /// As it was written, the way a place has its address. Missing for a whole city: every place there has it.
    pub address: Option<Asked>,
    /// The keys of a landmark or a district to look around.
    pub landmark: Vec<String>,
    /// How far around it.
    pub metres: f64,
}

/// Which places are landmarks. A business that may move is none, however well it is known.
#[derive(Debug, PartialEq, Serialize)]
pub struct Landmarks {
    /// The least prominence.
    pub prominence: f64,
    /// Up to here a place is at a landmark.
    pub metres: f64,
}

/// A longer text is no name with an address, and every word more is another place to split it.
const MOST_WORDS: usize = 6;

/// How far the places of a city are from its middle, in metres.
const CITY_REACH: f64 = 20_000.0;

/// Whether one of the words of a text says which place or which street is meant. A letter alone is a word that is still being typed.
fn tells(text: &str) -> bool {
    fold(text).split(' ').any(|word| word.chars().nth(1).is_some() && tells_apart(word))
}

/// Folded words between a kind and where to look for it: `pubs near`, `Hotels im`.
const BEFORE_A_PLACE: &[&str] = &[
    "in", "im", "am", "an", "at", "near", "nearby", "around", "by", "close", "next", "bei", "beim", "nahe", "naehe", "neben",
    "um", "rund",
];

/// Those that follow them: `in der Nähe von`, `close to the`. A `Museum of` something is one museum.
const FURTHER_BEFORE_A_PLACE: &[&str] = &["der", "die", "das", "dem", "den", "the", "of", "to", "von", "vom", "zu", "zum", "zur"];

pub fn query(request: &QueryRequest) -> Query {
    let names = keys(&KeysRequest { texts: vec![request.text.clone()] }).keys;
    Query {
        names: names.into_iter().map(|key| asked_name(key, request.similar)).collect(),
        splits: split(request),
        kinds: split_kinds(request),
        address: address::lookup(&request.text),
        landmarks: Landmarks { prominence: 0.7, metres: NEARBY },
    }
}

fn asked_name(key: String, similar: f64) -> Asked {
    let most = key.split(' ').map(word_weight).fold(0.0, f64::max);
    asked(key, similar, |word| word_weight(word) >= most)
}

/// Looks for the whole text, unless the words that do not tell are similar enough without the others: every place with London
/// in its name is similar to `london eye`, and none of them is an answer because of that.
fn asked(text: String, similar: f64, tells: impl Fn(&str) -> bool) -> Asked {
    let groups = |text: &str| trigrams(text).groups.len() as f64;
    let (telling, others) = (words(&text, &tells), words(&text, |word| !tells(word)));
    let whole = telling.is_empty() || groups(&others) < similar * groups(&text);
    Asked { lookup: if whole { text.clone() } else { telling }, text }
}

fn words(text: &str, keep: impl Fn(&str) -> bool) -> String {
    text.split(' ').filter(|word| keep(word)).collect::<Vec<_>>().join(" ")
}

/// Every way to read a text as the name of a place and its address, in either order: `Example Books High Street`.
/// Both need a word that tells the place apart, see `rank::compare`.
fn split(request: &QueryRequest) -> Vec<Split> {
    let words: Vec<&str> = request.text.split_whitespace().collect();
    if words.len() > MOST_WORDS {
        return vec![];
    }
    let mut splits = Vec::new();
    for i in 1..words.len() {
        let (left, right) = (words[..i].join(" "), words[i..].join(" "));
        for (name, address) in [(&left, &right), (&right, &left)] {
            if tells(name) && tells(address) {
                let keys = |text: &String| keys(&KeysRequest { texts: vec![text.clone()] }).keys;
                splits.extend(keys(name).into_iter().map(|name| Split {
                    name: asked_name(name, request.similar),
                    address: asked(address.clone(), request.similar, tells),
                    landmark: keys(address),
                }));
            }
        }
    }
    splits
}

/// Every way to read a text as a kind of place and where to look for it, in either order.
fn split_kinds(request: &QueryRequest) -> Vec<KindSplit> {
    let words: Vec<&str> = request.text.split_whitespace().collect();
    let to_keys = |texts: Vec<String>| keys(&KeysRequest { texts }).keys;
    let mut splits = Vec::new();
    for i in 1..words.len() {
        let (left, right) = words.split_at(i);
        for (kind, place) in [(left, right), (right, left)] {
            let place = after_prepositions(place);
            let folded = fold(&place.join(" "));
            let is_city = |word: &str| word_weight(word) <= CITY;
            let city = !folded.is_empty() && folded.split(' ').all(is_city);
            if place.len() > MOST_WORDS || !city && !tells(&folded) {
                continue;
            }
            // `Example Town London` is called Example Town.
            let own = place.iter().rposition(|word| !is_city(&fold(word))).map_or(place, |last| &place[..=last]);
            splits.push(KindSplit {
                kind: to_keys(vec![kind.join(" ")]),
                address: (!city).then(|| asked(place.join(" "), request.similar, tells)),
                landmark: to_keys(vec![place.join(" "), own.join(" ")]),
                metres: if city { CITY_REACH } else { NEARBY },
            });
        }
    }
    splits
}

fn after_prepositions<'a, 'b>(words: &'a [&'b str]) -> &'a [&'b str] {
    let mut rest = words;
    while let [first, others @ ..] = rest {
        let word = fold(first);
        let further = rest.len() < words.len() && FURTHER_BEFORE_A_PLACE.contains(&word.as_str());
        if others.is_empty() || !further && !BEFORE_A_PLACE.contains(&word.as_str()) {
            break;
        }
        rest = others;
    }
    rest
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

    fn asking(text: &str) -> QueryRequest {
        QueryRequest { text: text.into(), similar: 0.4 }
    }

    #[test]
    fn looks_for_what_tells_a_name_apart() {
        for (text, lookup) in [
            ("london inn", "inn"),
            ("the inn", "inn"),
            ("museum of london", "museum of"),
            // `the` alone is not similar enough to be found.
            ("the red muster", "the red muster"),
            ("beispiel muster wien", "beispiel muster wien"),
            // There is nothing else to look for.
            ("london", "london"),
            ("red muster", "red muster"),
        ] {
            assert_eq!(query(&asking(text)).names, [Asked { text: text.into(), lookup: lookup.into() }]);
        }
        assert_eq!(query(&asking("Café Übel")).names[1].lookup, "uebel");
    }

    #[test]
    fn reads_a_text_as_name_and_address() {
        let splits = |text: &str| -> Vec<(String, String)> {
            split(&asking(text)).into_iter().map(|s| (s.name.text, s.address.text)).collect()
        };
        let pair = |name: &str, address: &str| (name.to_string(), address.to_string());
        assert_eq!(splits("Muster 1060"), [pair("muster", "1060"), pair("1060", "Muster")]);
        assert_eq!(splits("Muster Beispielstraße 12")[0], pair("muster", "Beispielstraße 12"));
        assert!(!splits("Muster Beispiel Straße").contains(&pair("muster beispiel", "Straße")));
        // The town alone, a kind of place alone, a number alone and a letter alone say nothing.
        for text in ["", "muster", "muster wien", "hotel wien", "cafe beispielgasse", "muster 12", "muster street", "muster b"] {
            assert_eq!(splits(text), [], "{text}");
        }
        assert_eq!(splits("one two three four five six seven"), []);
    }

    #[test]
    fn looks_for_what_tells_an_address_apart() {
        for (text, address, lookup) in [
            ("Muster Weg Street 12", "Weg Street 12", "Weg"),
            ("Muster London Übel", "London Übel", "Übel"),
            ("Muster Beispielsweg Street", "Beispielsweg Street", "Beispielsweg Street"),
            ("Muster Beispiel", "Beispiel", "Beispiel"),
        ] {
            let splits = split(&asking(text));
            let split = splits.iter().find(|s| s.name.text == "muster" && s.address.text == address).unwrap();
            assert_eq!(split.address.lookup, lookup);
            assert_eq!(split.name.lookup, "muster");
            assert_eq!(split.landmark, keys(&KeysRequest { texts: vec![address.into()] }).keys);
        }
    }

    #[test]
    fn reads_a_text_as_a_kind_and_where_to_look() {
        let has = |text: &str, kind: &str, place: &str, landmark: &str| {
            split_kinds(&asking(text)).iter().any(|s| {
                s.kind[0] == kind
                    && s.address.as_ref().is_some_and(|a| a.text == place)
                    && s.landmark.contains(&landmark.into())
                    && s.metres == NEARBY
            })
        };
        for (text, place, landmark) in [
            ("bars Muster", "Muster", "muster"),
            ("Muster bars", "Muster", "muster"),
            ("bars in Muster Town", "Muster Town", "muster town"),
            ("Bars, Muster Wien", "Muster Wien", "muster"),
            ("bars in der Nähe vom Muster Turm", "Muster Turm", "muster turm"),
            ("bars close to the Muster Tower", "Muster Tower", "muster tower"),
            ("bars SE1", "SE1", "se1"),
            // The town belongs to this name.
            ("bars London Muster", "London Muster", "london muster"),
        ] {
            assert!(has(text, "bars", place, landmark), "{text}");
        }
        assert!(has("fast food Muster", "fast food", "Muster", "muster"));
        for text in [
            "",
            "bars",
            "bars in",
            "bars 12",
            "bars street",
            "bars m",
            "museum of london",
            "bars in one two three four five six seven",
        ] {
            assert!(split_kinds(&asking(text)).iter().all(|s| s.kind[0] != "bars" && s.kind[0] != "museum"), "{text}");
        }
    }

    #[test]
    fn looks_for_a_kind_in_a_whole_city() {
        for text in ["bars Wien", "Wien bars", "bars in Wien"] {
            let splits = split_kinds(&asking(text));
            let city = splits.iter().find(|s| s.kind == ["bars"]).unwrap();
            assert_eq!(
                (&city.address, &city.landmark[..], city.metres),
                (&None, &["wien".to_string()][..], CITY_REACH),
                "{text}"
            );
        }
    }

    #[test]
    fn similarity_forgives_a_typing_error() {
        assert_eq!(similarity("stephansdom", "stephansdom"), 1.0);
        assert!(similarity("stefansdom", "stephansdom") > 0.55);
        assert!(similarity("stephansdom", "staatsoper") < 0.3);
        assert_eq!(similarity("", ""), 0.0);
    }
}
