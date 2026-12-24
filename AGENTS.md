# Instructions for agents

## Public repository

Everything here counts as published: code, commits, pull requests, issues, workflow logs, release notes and test data. Never add credentials, imported datasets, personal data or internal planning. Test data is synthetic.

## Structure

| Path | Content |
|---|---|
| `crates/gkp-core` | Catalog rules in Rust: search keys, matching, fact resolution, opening hours, ranking. No I/O, no clock, no state. |
| `crates/gkp-ffi` | The C interface of the rules |
| `app/Gkp.Engine` | .NET wrapper of the native library |
| `app/Gkp.Platform` | The only service process: HTTP API, authorization, persistence, publishing. Serves the built UI. |
| `app/ui` | Vue UI with `@cocoar/vue-*`. Uses the HTTP API like any other client. |
| `database` | Migrations, reference data and the rights of import tools |
| `tools/Gkp.Import` | Optional import tool. Delivers into the schema `intake`, never into `catalog`. |
| `tests` | .NET tests and the smoke test of the container image |

## Rules

- The service runs with nothing but PostgreSQL with PostGIS. An import tool is never needed to start or to answer a request.
- A rule has one implementation. What is computed from the facts of a place belongs into `gkp-core`; whatever it needs is passed in.
- `Gkp.Platform` is the only writer of `catalog`, and every change goes through `CatalogWriter`: one transaction, one lock, one revision.
- An answer reads one state of the catalog: one statement or one repeatable-read transaction.
- What is not known stays unknown. A place missing in an import is not closed, and an empty search in an area without coverage proves nothing.
- A report of what is wrong at a place is no change of the catalog. It lies in the schema `inbox`, never waits for the lock of `CatalogWriter`, and only editors and whoever wrote it see what it says.
- Who uses the service is counted without IP address, path or search text, never on the way of a request to the database, and never waits for the lock of `CatalogWriter`.
- The service only reads the schema `operation`. Whoever runs the backup writes it.
- A place is never deleted, and its identifier is never reused.
- Never edit a migration that is on `main`: add another one.

## Commands

| Command | Purpose |
|---|---|
| `./check` | Everything CI checks. `./check engine` runs one part: `scripts`, `audit`, `engine`, `dotnet`, `ui` or `image`. Needs `shellcheck`, `actionlint` and `cargo-audit`. |
| `cargo test --workspace` | Rules of the engine |
| `cargo clippy --workspace --all-targets` and `cargo fmt --check` | Lints and format |
| `dotnet build Gkp.slnx` | Builds the engine and the .NET projects |
| `dotnet test --solution Gkp.slnx` | .NET tests. The integration tests start PostGIS in Docker. |

## Commits and pull requests

- Write commit subjects and pull request titles in imperative English and start with the effect of the change: `Add`, `Fix`, `Enhance`, `Refactor`, `Update` or `Breaking Change`. The release notes group by this word, and `Update ci …` stands under Maintenance.
- The Factory workflow `release` makes a release: it writes the tour, asks for approval, pushes the tag `v<version>` and waits for `release.yml`. The tag is the version, nothing in the repository stores it.
- Never create or push a release tag without an explicit request.
