//! Stateless catalog rules: text keys, record matching, fact resolution, doubtful positions, opening hours and ranking.
//!
//! Nothing here reads files, the network, a database or the clock. Whatever a rule needs, the host passes in,
//! so the same input always gives the same result.
pub mod address;
pub mod doubt;
pub mod geo;
pub mod hours;
pub mod matching;
pub mod rank;
pub mod resolve;
pub mod text;

use serde::de::DeserializeOwned;
use serde::{Deserialize, Serialize};

/// Changes whenever a rule can give another result for the same input. Hosts store it with their decisions.
pub const RULES_VERSION: &str = "2026.12.12";

#[derive(Debug, PartialEq)]
pub struct InvalidRequest(pub String);

/// Runs one operation on a JSON request. The single entry point of every binding.
pub fn call(operation: &str, request: &[u8]) -> Result<Vec<u8>, InvalidRequest> {
    match operation {
        "keys" => run(request, |r: Batch<text::KeysRequest>| each(r, text::keys)),
        "query" => run(request, |r: text::QueryRequest| Ok(text::query(&r))),
        "match" => run(request, |r: Batch<matching::Request>| each(r, matching::decide)),
        "match_area" => run(request, |r: matching::AreaRequest| Ok(Results { items: matching::decide_area(&r) })),
        "identify" => run(request, |r: Batch<matching::Request>| each(r, matching::identify)),
        "accept" => run(request, |r: Batch<matching::Link>| Ok(Results { items: matching::accept(&r.items) })),
        "continuity" => run(request, |r: Batch<matching::ContinuityRequest>| each(r, matching::continuity)),
        "duplicate" => run(request, |r: Batch<matching::DuplicateRequest>| each(r, matching::duplicate)),
        "resolve" => run(request, resolve::resolve_all),
        "called" => run(request, |r: Batch<doubt::CalledRequest>| each(r, doubt::called)),
        "doubt" => run(request, |r: Batch<doubt::Request>| each(r, doubt::judge)),
        "hours" => run(request, |r: hours::Request| hours::evaluate(&r)),
        "opening" => run(request, |r: Batch<hours::MomentRequest>| {
            Ok(Results { items: r.items.iter().map(hours::opening).collect::<Result<_, _>>()? })
        }),
        "rank" => run(request, |r: rank::Request| Ok(rank::rank(&r))),
        _ => Err(InvalidRequest(format!("unknown operation '{operation}'"))),
    }
}

#[derive(Deserialize)]
pub struct Batch<T> {
    items: Vec<T>,
}

#[derive(Serialize)]
struct Results<T> {
    items: Vec<T>,
}

fn each<T, R: Serialize>(batch: Batch<T>, rule: impl Fn(&T) -> R) -> Result<impl Serialize, String> {
    Ok(Results { items: batch.items.iter().map(rule).collect() })
}

fn run<T: DeserializeOwned, R: Serialize>(
    request: &[u8],
    rule: impl FnOnce(T) -> Result<R, String>,
) -> Result<Vec<u8>, InvalidRequest> {
    let request = serde_json::from_slice(request).map_err(|e| InvalidRequest(e.to_string()))?;
    let result = rule(request).map_err(InvalidRequest)?;
    serde_json::to_vec(&result).map_err(|e| InvalidRequest(e.to_string()))
}
