# Development

## Build and test

Needs the .NET SDK of [global.json](../global.json), the Rust toolchain of [rust-toolchain.toml](../rust-toolchain.toml), Node.js 22 with pnpm, and Docker for the integration tests.

`./check` runs everything that CI runs, and `./check ui` one part of it. All commands are in [AGENTS.md](../AGENTS.md#commands).

## Run

Put the settings for development into `app/Gkp.Platform/data/configuration.local.json`, which Git ignores:

```json
{ "ConnectionStrings": { "Catalog": "Host=…" } }
```

`dotnet run --project app/Gkp.Platform` then serves this computer at `http://localhost:5180`, without a sign-in and with every permission.

The user interface runs on its own, in `app/ui`:

| Command | Purpose |
|---|---|
| `pnpm dev` | With sample data and without the service. The cookie `mock-user` chooses who you are: `editor`, `carer`, `reporter`, `reader` or `nobody`. |
| `pnpm dev:api` | With the service at `http://localhost:5180` |
| `pnpm theme` | With the Theme Editor of Cocoar. It writes `src/theme.json` and the style sheet that is made from it. |

## These pages

What a user sees or can set is described here in the pull request that changes it, with its pictures. [AGENTS.md](../AGENTS.md#documentation-and-pictures) has the rules.

`./check docs` finds links to pages, headings and pictures that do not exist, and pictures that no page shows.

### Pictures

The pictures show the real user interface with the sample data, at a fixed time. A script takes them, each in the light and in the dark appearance:

```sh
cd app/ui
pnpm pictures                       # all of them
pnpm pictures -g "place|search"     # some, by name
PICTURES_OUT=/tmp/look pnpm pictures   # into another folder, to look at them first
```

A picture whose page looks the same gets the same file, so Git shows what changed. [pictures.spec.ts](../app/ui/pictures/pictures.spec.ts) lists them. A new view gets an entry there. CI takes all of them as well, so that none of them stops working, and throws them away.

The photos of the sample places are generated. Neither the places nor the authors that the pages name exist.

## Release

The workflow `release` of the [CodeAlta Factory](https://github.com/cocoar-dev/codealta-factory) makes a release. Nothing in the repository stores the version: the tag is the version.

```mermaid
flowchart LR
  A[CI passed on main] --> B[Collect the changes]
  B --> C[Write the tour]
  C --> D[Check it]
  D -->|rework| C
  D --> E{An agent decides}
  E -->|not sure| P{A person decides}
  P -->|rework| C
  P -->|release| F
  E -->|rework| C
  E -->|release| F[Push the tag]
  F --> G[Build, test and push the image]
  G --> H[Publish the notes with the tour]
```

```sh
alta factory start --workflow release --input version=0.1.0 --stdin <<< "What this release is about"
```

A version with a suffix, such as `0.2.0-beta.1`, is a pre-release: its image also gets the tag `staging`, all others get `latest`.

The notes of a release have one line for each merged pull request, sorted by how its title begins. That is why [titles have a form](../AGENTS.md#commits-and-pull-requests).
