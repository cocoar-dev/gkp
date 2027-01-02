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
| `docs` | What people who use, run or develop the service read, with its pictures in `docs/img` |
| `.alta/factory` | The workflow that makes a release, with its agents |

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
| `./check` | Everything CI checks. `./check engine` runs one part: `scripts`, `docs`, `audit`, `engine`, `dotnet`, `ui` or `image`. Needs `shellcheck`, `actionlint` and `cargo-audit`. |
| `cargo test --workspace` | Rules of the engine |
| `cargo clippy --workspace --all-targets` and `cargo fmt --check` | Lints and format |
| `dotnet build Gkp.slnx` | Builds the engine and the .NET projects |
| `dotnet test --solution Gkp.slnx` | .NET tests. The integration tests start PostGIS in Docker. |
| `pnpm pictures -g "place\|search"` in `app/ui` | Takes these pictures of the documentation anew, all of them without `-g` |

## Documentation and pictures

- **The pull request that changes what somebody sees, sets or calls also changes `docs/`, pictures included.** A feature or a fix without it is not finished. When nothing has to change there, the pull request says so.
- Edit the page that has the topic, and rewrite the sentence that is no longer true instead of adding one after it. A fact stands in one place, other pages link to it.
- Write in English, short, and for what the reader wants to do. A new page gets a row in `docs/README.md`.
- When a picture shows something else than before, take it anew with `pnpm pictures -g <name>` and look at it, light and dark. A new view gets an entry in `app/ui/pictures/pictures.spec.ts` and stands in the section that explains it. Commit only pictures that look different.
- The pictures show the sample data of `app/ui/mock`, never a real installation. When a sample is missing for what a picture should show, add it there. Photos of sample places are generated: no real place, no person, no writing.
- The text for those who cannot see a picture says what it shows.

## Commits and pull requests

The title of a pull request becomes one line in the notes of the release, and its first word decides under which heading:

| Title begins with | Heading |
|---|---|
| `Breaking Change` | Breaking Changes |
| `Add` | New Features |
| `Fix` | Bug Fixes |
| `Enhance`, `Refactor` | Enhancements |
| `Update dependencies` | Dependencies |
| `Add`, `Fix` or `Update`, then `ci` | Maintenance |
| `Add`, `Fix` or `Update`, then `doc…`, `test…`, `example…`, `translation…` | Documentation, Tests, Examples |
| anything else | Misc, so avoid it |

- Write a plain sentence in the imperative, in English: `Fix the date fields in English, which put the month first`. Commit subjects have the same form.
- Choose the word for the user, not for the diff. Something new is `Add`, something that was wrong is `Fix`, something that got better is `Enhance`. `Breaking Change` is for what callers of the API or operators have to act on.
- A pull request has one purpose. Its text says why, what the user notices, and which pages of `docs/` changed.
- The label `skip-release-notes` keeps a pull request out of the notes.

## Releases

- Only the Factory workflow `release` makes a release. It collects the changes, writes the tour with pictures of `docs/img`, has an agent decide, or a person when that one is not sure, pushes the tag `v<version>` and waits for `release.yml`. The tag is the version, nothing in the repository stores it. [How it runs](docs/development.md#release).
- Never create or push a release tag by hand, and never start the workflow without an explicit request.
