//! Addresses in a query: `9 Example St, Town AB1 2CD`. A street alone is none, because nobody asks for everything in it.
use crate::matching::Numbers;
use crate::text::{connects, fold, is_kind_of_street, similarity, transliterate, word_weight, written_out};
use serde::Serialize;
use std::ops::RangeInclusive;

/// What to ask an index for to get the places at an address.
#[derive(Debug, PartialEq, Serialize)]
pub struct Lookup {
    /// The whole query. The more of it an address has, the better it is.
    pub text: String,
    /// The number of a house with the words next to it, one for each number.
    pub doors: Vec<String>,
    /// A postcode that stands for a few houses, with its gap.
    pub postcode: Option<String>,
}

/// What a house with the number in the street counts, and what the rest of its address adds.
const AT_THE_DOOR: f64 = 0.7;
const REST: f64 = 0.12;
/// `9` is not `9a`, but next to it.
const SAME_NUMBER: f64 = 0.02;
/// What counts without such a house: the houses with the same postcode, or the one with another postcode.
const SAME_POSTCODE: f64 = 0.65;
const OTHER_POSTCODE: f64 = 0.6;

/// From here on a word of a name is the asked one. The rest is a typing error.
const SAME_WORD: f64 = 0.6;

/// More words than these do not belong to the number of a house.
const MOST_WORDS: usize = 4;

/// What is inside of a house: `Unit 5`, `Top 3`.
const INSIDE: &[&str] =
    &["unit", "units", "flat", "shop", "suite", "level", "floor", "kiosk", "stand", "top", "stiege", "tuer", "tur", "apartment"];

#[derive(Debug)]
enum Token {
    /// As it was written, and what it says.
    Number(String, Numbers),
    /// A word of a street in both spellings.
    Word([String; 2]),
    Postcode(String),
    Comma,
}

/// An address, as far as somebody typed it.
pub struct Asked(Vec<Token>);

/// The address of a place, for a comparison with the asked one.
pub struct Found<'a> {
    pub street: &'a str,
    /// Street, postcode and town.
    pub address: &'a str,
    /// The search keys of its names.
    pub names: &'a [String],
}

/// How a place fits an asked address.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct Score {
    /// From 0 to 1.
    pub value: f64,
    /// The place is in the house that was asked for, and not only close to it.
    pub at_the_door: bool,
}

#[derive(Clone, Copy, PartialEq)]
enum Fit {
    Door(f64),
    Postcode,
    OtherPostcode,
    None,
}

struct House {
    written: String,
    numbers: Numbers,
    street: [String; 2],
}

pub fn lookup(text: &str) -> Option<Lookup> {
    let asked = Asked::new(text);
    let doors: Vec<String> = (0..asked.0.len()).filter_map(|i| asked.door(i)).collect();
    let postcode = asked.postcode().map(String::from);
    (!doors.is_empty() || postcode.is_some()).then(|| Lookup { text: text.into(), doors, postcode })
}

impl Asked {
    pub fn new(text: &str) -> Self {
        Self(tokens(text))
    }

    /// How well each place is at the address, from 0 to 1. What fits less is only an answer when nothing fits better.
    ///
    /// `near` says whether the places that only share the postcode are an answer.
    pub fn scores(&self, places: &[Found], near: impl Fn(&[usize]) -> bool) -> Vec<Score> {
        let rests: Vec<Vec<Token>> =
            places.iter().map(|p| tokens(p.address.strip_prefix(p.street).unwrap_or_default())).collect();
        let fits: Vec<Fit> = places.iter().zip(&rests).map(|(place, rest)| self.fit(place, rest, &rests)).collect();
        let at_the_door = fits.iter().any(|fit| matches!(fit, Fit::Door(_)));
        let same_postcode: Vec<usize> = (0..fits.len()).filter(|i| fits[*i] == Fit::Postcode).collect();
        let near = !at_the_door && !same_postcode.is_empty() && near(&same_postcode);
        let score = |fit| match fit {
            Fit::Door(score) => score,
            Fit::Postcode if near => SAME_POSTCODE,
            Fit::OtherPostcode if !at_the_door && same_postcode.is_empty() => OTHER_POSTCODE,
            _ => 0.0,
        };
        fits.into_iter().map(|fit| Score { value: score(fit), at_the_door: matches!(fit, Fit::Door(_)) }).collect()
    }

    fn postcode(&self) -> Option<&str> {
        self.0.iter().find_map(|token| match token {
            Token::Postcode(postcode) => Some(postcode.as_str()),
            _ => None,
        })
    }

    /// The number at a position with the words around it that can be the name of a street.
    fn door(&self, number: usize) -> Option<String> {
        let Token::Number(written, _) = &self.0[number] else {
            return None;
        };
        let words = |token: &Token| match token {
            Token::Word([word, _]) => Some(word.clone()),
            _ => None,
        };
        let before = self.0[..number].iter().rev().map_while(words).take(MOST_WORDS);
        let after = self.0[number + 1..].iter().map_while(words).take(MOST_WORDS);
        let names: Vec<String> =
            before.chain(after).filter(|w| w.chars().nth(1).is_some() && !is_kind_of_street(w) && !connects(w)).collect();
        (!names.is_empty()).then(|| format!("{written} {}", names.join(" ")))
    }

    /// `rests` is what the addresses of all places have besides the street.
    fn fit(&self, place: &Found, rest: &[Token], rests: &[Vec<Token>]) -> Fit {
        let postcode = rest.iter().find_map(|token| match token {
            Token::Postcode(postcode) => Some(postcode.as_str()),
            _ => None,
        });
        // Some sights have their address only as their name: `9 Example Street`.
        let houses = houses(place.street).into_iter().chain(place.names.iter().flat_map(|name| houses(name)));
        let doors = houses.filter_map(|house| {
            let (number, used) = (0..self.0.len()).find_map(|i| Some((i, self.at(i, &house)?)))?;
            let Token::Number(written, _) = &self.0[number] else {
                return None;
            };
            let same = if *written == house.written { SAME_NUMBER } else { 0.0 };
            let address = AT_THE_DOOR + same + REST * self.share(rest, &used);
            // Of those in the house the one with the name is meant: `Example Books, 9 High Street`.
            Some((number, address + (1.0 - address) * self.named(place.names, &used, rests)))
        });
        match doors.max_by(|(_, a), (_, b)| a.total_cmp(b)) {
            Some((number, _)) if self.contradicts(rest, number) => Fit::OtherPostcode,
            Some((_, score)) => Fit::Door(score),
            None if postcode.is_some() && postcode == self.postcode() => Fit::Postcode,
            None => Fit::None,
        }
    }

    /// The words that name the house, when the number at a position is one of it and the name of its street is next to it.
    fn at(&self, number: usize, house: &House) -> Option<RangeInclusive<usize>> {
        let Token::Number(_, asked) = &self.0[number] else {
            return None;
        };
        if !asked.overlap(&house.numbers) {
            return None;
        }
        let after = (number + 1..self.0.len()).find(|end| is_street(&self.0[number + 1..=*end], house)).map(|end| number..=end);
        after.or_else(|| (0..number).find(|start| is_street(&self.0[*start..number], house)).map(|start| start..=number))
    }

    /// How much of the rest of an address the query has. What names the house says nothing about the town: `9 Exampleton Street`.
    fn share(&self, rest: &[Token], used: &RangeInclusive<usize>) -> f64 {
        let has = |token: &&Token| self.0.iter().enumerate().any(|(i, asked)| !used.contains(&i) && same(asked, token));
        let parts: Vec<&Token> = rest.iter().filter(|token| !matches!(token, Token::Comma)).collect();
        if parts.is_empty() { 0.0 } else { parts.iter().filter(|token| has(token)).count() as f64 / parts.len() as f64 }
    }

    /// How much of one of the names the query has. A word of the address is none of a name: in `9 London Street, London` nobody asks
    /// for the `London Café` in another town.
    fn named(&self, names: &[String], used: &RangeInclusive<usize>, rests: &[Vec<Token>]) -> f64 {
        let is_address = |token: &Token| rests.iter().flatten().any(|rest| same(rest, token));
        let asked = self.0.iter().enumerate().filter(|(i, token)| !used.contains(i) && !is_address(token));
        let asked: Vec<&[String; 2]> =
            asked.filter_map(|(_, token)| if let Token::Word(word) = token { Some(word) } else { None }).collect();
        let has = |word: &str| asked.iter().any(|asked| asked.iter().any(|a| similarity(a, &street_word(word)) >= SAME_WORD));
        let shares = names.iter().map(|name| {
            let weight = |keep: &dyn Fn(&str) -> bool| name.split(' ').filter(|word| keep(word)).map(word_weight).sum::<f64>();
            let all = weight(&|_| true);
            if all > 0.0 { weight(&has) / all } else { 0.0 }
        });
        shares.fold(0.0, f64::max)
    }

    /// Whether the query has a postcode, and it is another one. `number` is the one of the house.
    fn contradicts(&self, rest: &[Token], number: usize) -> bool {
        let is_postcode = |token: &&Token| match token {
            Token::Postcode(_) => true,
            Token::Number(written, _) => written.len() >= 4 && written.bytes().all(|b| b.is_ascii_digit()),
            _ => false,
        };
        let asked = self.0.iter().enumerate().filter(|(i, _)| *i != number).map(|(_, token)| token);
        let asked: Vec<&Token> = asked.filter(is_postcode).collect();
        let own: Vec<&Token> = rest.iter().filter(is_postcode).collect();
        !asked.is_empty() && !own.is_empty() && !asked.iter().any(|a| own.iter().any(|b| same(a, b)))
    }
}

fn same(a: &Token, b: &Token) -> bool {
    match (a, b) {
        (Token::Number(a, _), Token::Number(b, _)) | (Token::Postcode(a), Token::Postcode(b)) => a == b,
        (Token::Word(a), Token::Word(b)) => a.iter().any(|word| b.contains(word)),
        _ => false,
    }
}

/// Whether these are the words of the street of a house. Gaps are a matter of spelling: `Examplestraße`, `Example Straße`.
fn is_street(tokens: &[Token], house: &House) -> bool {
    joined(tokens).is_some_and(|name| name.iter().any(|name| house.street.contains(name)))
}

/// The words in both spellings without gaps, or nothing when something else is between them.
fn joined(tokens: &[Token]) -> Option<[String; 2]> {
    let mut name = [String::new(), String::new()];
    for token in tokens {
        let Token::Word(word) = token else {
            return None;
        };
        name.iter_mut().zip(word).for_each(|(name, word)| name.push_str(word));
    }
    (!name[0].is_empty()).then_some(name)
}

/// The houses of `Ground Floor, 9 Example Street`: each part with a street and a number.
fn houses(street: &str) -> Vec<House> {
    tokens(street).split(|token| matches!(token, Token::Comma)).filter_map(house).collect()
}

fn house(mut part: &[Token]) -> Option<House> {
    let is_number = |token: &Token| matches!(token, Token::Number(..));
    let is_inside = |token: &Token| matches!(token, Token::Word([word, _]) if INSIDE.contains(&word.as_str()));
    while let [first, _, rest @ ..] = part
        && is_inside(first)
    {
        part = rest;
    }
    let end = part.iter().skip(1).position(is_inside).map_or(part.len(), |i| i + 1);
    let part = &part[..end];
    let (number, name) = if is_number(part.first()?) {
        let end = part.iter().skip(1).position(is_number).map_or(part.len(), |i| i + 1);
        (0, &part[1..end])
    } else {
        // What follows the number is a door: `Example Straße 9 3`, `Example Straße 9 a`.
        let number = part.iter().position(is_number)?;
        let is_door = |token: &Token| is_number(token) || matches!(token, Token::Word([word, _]) if word.chars().count() == 1);
        if !part[number..].iter().all(is_door) {
            return None;
        }
        (number, &part[..number])
    };
    match &part[number] {
        Token::Number(written, numbers) => Some(House { written: written.clone(), numbers: *numbers, street: joined(name)? }),
        _ => None,
    }
}

fn tokens(text: &str) -> Vec<Token> {
    let text = text.replace('–', "-").replace(" - ", "-").to_lowercase();
    let mut tokens = Vec::new();
    for part in text.split([',', ';', '\n']) {
        let words: Vec<&str> = part.split_whitespace().collect();
        let mut i = 0;
        while i < words.len() {
            let (word, next) = (words[i], words.get(i + 1).copied());
            i += 1;
            if let Some(next) = next.filter(|next| is_outward(word) && is_inward(next)) {
                tokens.push(Token::Postcode(format!("{word} {next}")));
                i += 1;
            } else if let Some((outward, inward)) =
                word.len().checked_sub(3).and_then(|at| word.split_at_checked(at)).filter(|(a, b)| is_outward(a) && is_inward(b))
            {
                tokens.push(Token::Postcode(format!("{outward} {inward}")));
            } else if let Some(numbers) = Numbers::new(word).filter(|_| !is_ordinal(word, next.is_some())) {
                tokens.push(Token::Number(word.into(), numbers));
            } else {
                let (folded, written) = (fold(word), transliterate(word));
                let both = folded.split(' ').zip(written.split(' ')).filter(|(word, _)| !word.is_empty());
                tokens.extend(both.map(|(a, b)| Token::Word([street_word(a), street_word(b)])));
            }
        }
        tokens.push(Token::Comma);
    }
    tokens
}

/// `42nd Street`, `Straße des 17. Juni`.
fn is_ordinal(word: &str, followed: bool) -> bool {
    let end = word.trim_start_matches(|c: char| c.is_ascii_digit());
    matches!(end, "st" | "nd" | "rd" | "th") || end == "." && followed
}

/// The first half of a British postcode: `AB1`, `A1B`.
fn is_outward(word: &str) -> bool {
    let letters = word.bytes().take_while(u8::is_ascii_lowercase).count();
    let rest = &word.as_bytes()[letters..];
    (1..=2).contains(&letters)
        && (1..=2).contains(&rest.len())
        && rest[0].is_ascii_digit()
        && rest.iter().all(u8::is_ascii_alphanumeric)
}

/// The second half: `2CD`. Without it the postcode is that of a whole district.
fn is_inward(word: &str) -> bool {
    matches!(word.as_bytes(), [number, a, b] if number.is_ascii_digit() && a.is_ascii_lowercase() && b.is_ascii_lowercase())
}

/// A word of the name of a street, written out: `Beispielstr` is `beispielstrasse`.
fn street_word(word: &str) -> String {
    match word {
        w if w.len() > 3 && w.ends_with("str") => format!("{w}asse"),
        w if w.len() > 4 && w.ends_with("pl") => format!("{w}atz"),
        w => written_out(w).into(),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn doors(text: &str) -> Vec<String> {
        lookup(text).map(|l| l.doors).unwrap_or_default()
    }

    /// The scores of places with street, postcode and town.
    fn scores(asked: &str, places: &[(&str, &str)]) -> Vec<f64> {
        let addresses: Vec<String> = places.iter().map(|(street, rest)| format!("{street} {rest}")).collect();
        let found: Vec<Found> =
            places.iter().zip(&addresses).map(|((street, _), address)| Found { street, address, names: &[] }).collect();
        Asked::new(asked).scores(&found, |_| true).into_iter().map(|score| score.value).collect()
    }

    fn is_at(asked: &str, street: &str) -> bool {
        scores(asked, &[(street, "")])[0] > 0.0
    }

    #[test]
    fn looks_for_a_number_with_its_street() {
        assert_eq!(doors("9 Muster St, Town"), ["9 muster"]);
        assert_eq!(doors("Währinger Straße 12"), ["12 wahringer"]);
        assert_eq!(doors("Example Books, 9 Exampleton Street W1"), ["9 exampleton w1"]);
        for text in ["", "muster", "Muster Street", "9 Street", "9", "AB1", "42nd Street", "Platz 5"] {
            assert_eq!(lookup(text), None, "{text}");
        }
    }

    #[test]
    fn knows_a_postcode_of_a_few_houses() {
        let postcode = |text: &str| lookup(text).and_then(|l| l.postcode);
        for text in ["AB1 2CD", "ab12cd", "9 Muster St, Town AB1 2CD, UK"] {
            assert_eq!(postcode(text).as_deref(), Some("ab1 2cd"), "{text}");
        }
        assert_eq!(postcode("A1B 2CD").as_deref(), Some("a1b 2cd"));
        for text in ["AB1", "1060", "Muster 1060 Wien", "ABC1 2CD"] {
            assert_eq!(postcode(text), None, "{text}");
        }
    }

    #[test]
    fn an_address_has_many_spellings() {
        for (asked, street) in [
            ("7 Muster St", "7 Muster Street"),
            ("7 muster street", "7 MUSTER ST."),
            ("Muster Street 7", "7 Muster Street"),
            ("7 Muster St, Town", "Ground Floor, 7 Muster Street"),
            ("7 Muster St", "Unit 5 7 Muster Street"),
            ("7 Muster St", "7 Muster Street Unit 5"),
            ("7 Muster St", "7a Muster Street"),
            ("17 Muster St", "16-18 Muster Street"),
            ("16 – 18 Muster St", "17 Muster Street"),
            ("Übelweg 3", "Uebelweg 3"),
            ("uebelweg 3", "Übelweg 3"),
            ("Beispielstr. 12", "Beispiel Straße 12/3"),
            ("Beispiel Strasse 12/3", "Beispielstraße 12"),
            ("Beispielstraße 12", "Beispielstraße 12 Top 3"),
            ("Straße des 17. Juni 135", "Straße des 17. Juni 135"),
            ("12 West 42nd St", "12 West 42nd Street"),
            ("Muster Books 7 Muster St Town", "7 Muster Street"),
        ] {
            assert!(is_at(asked, street), "{asked}: {street}");
        }
    }

    #[test]
    fn another_house_is_no_answer() {
        for (asked, street) in [
            ("7 Muster St", "9 Muster Street"),
            ("7 Muster St", "17 Muster Street"),
            ("7 Muster St", "7 Muster Road"),
            ("7 Muster St", "7 Upper Muster Street"),
            ("7 Upper Muster St", "7 Muster Street"),
            ("7 Muster St", "Muster Street"),
            ("7 Muster St", ""),
            ("Muster Street", "7 Muster Street"),
            ("12 West 42nd St", "12 West 43rd Street"),
            ("Straße des 17. Juni 135", "Straße des 17. Juni 100"),
        ] {
            assert!(!is_at(asked, street), "{asked}: {street}");
        }
    }

    #[test]
    fn the_town_tells_streets_apart() {
        let places = [("7 Muster Street", "XY9 8ZZ Elsewhere"), ("7 Muster Street", "AB1 2CD Town")];
        let found = scores("7 Muster St", &places);
        assert_eq!(found[0], found[1]);
        let found = scores("7 Muster St, Town", &places);
        assert!(found[0] > 0.0 && found[1] > found[0]);
        // The name of the street is not the town.
        let named = [("7 Muster Street", "AB1 2CD Muster"), ("7 Muster Street", "XY9 8ZZ Elsewhere")];
        let found = scores("7 Muster St, Elsewhere", &named);
        assert!(found[1] > found[0]);
        let found = scores("7 Muster St, Muster", &named);
        assert!(found[0] > found[1]);
        // The postcode rules the other one out.
        let found = scores("7 Muster St, AB1 2CD", &places);
        assert!(found[0] == 0.0 && found[1] > 0.0);
        let places = [("Beispielweg 7", "1060 Wien"), ("Beispielweg 7", "8010 Graz")];
        let found = scores("Beispielweg 7, 8010", &places);
        assert!(found[0] == 0.0 && found[1] > 0.0);
    }

    #[test]
    fn what_fits_less_needs_nothing_better() {
        let (door, neighbour, other) =
            (("7 Muster Street", "AB1 2CD"), ("9 Muster Street", "AB1 2CD"), ("7 Muster Street", "XY9 8ZZ"));
        let asked = "7 Muster Street AB1 2CD";
        let answers = |places: &[(&str, &str)]| scores(asked, places).into_iter().map(|s| s > 0.0).collect::<Vec<_>>();
        assert_eq!(answers(&[door, neighbour, other]), [true, false, false]);
        assert_eq!(answers(&[neighbour, other]), [true, false]);
        // Whoever typed the postcode may have made a mistake.
        assert_eq!(answers(&[other]), [true]);
    }

    #[test]
    fn the_same_number_comes_before_one_with_a_letter() {
        let found = scores("7 Muster St", &[("7a Muster Street", ""), ("7 Muster Street", "")]);
        assert!(found[1] > found[0]);
    }
}
