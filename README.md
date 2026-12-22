# GKP

Geographic data management and processing platform.

## Build

Needs the .NET SDK of [global.json](global.json), the Rust toolchain of [rust-toolchain.toml](rust-toolchain.toml), Node.js 22 with pnpm, and Docker for the integration tests. The commands are in [AGENTS.md](AGENTS.md).

## Run

The service needs PostgreSQL with PostGIS. It reads its settings from `data/configuration.json` next to it and then from the environment, for example `ConnectionStrings__Catalog`. For development, put them into `app/Gkp.Platform/data/configuration.local.json`, which Git ignores:

```json
{ "ConnectionStrings": { "Catalog": "Host=…" } }
```

The service answers a limited number of requests at the same time and refuses the rest with `503` and `Retry-After`. `Load__Parallel` (16), `Load__Waiting` (100) and `Load__TimeoutSeconds` (10) change the limits.

## Import

An optional tool delivers places of Overture Maps and OpenStreetMap, and what Wikidata adds to them, into the schema `intake`, with a role that has the rights of [importer-role.sql](database/importer-role.sql).

```sh
export GKP_IMPORT_CONNECTION="Host=…"
dotnet run --project tools/Gkp.Import -c Release -- overture --region vienna
dotnet run --project tools/Gkp.Import -c Release -- osm --region vienna
dotnet run --project tools/Gkp.Import -c Release -- wikidata --region vienna
```

Any other region needs `--bbox west,south,east,north`, and for OpenStreetMap `--file` with an extract (`.osm.pbf`) that covers it. Opening hours of OpenStreetMap are only taken over when they are understood completely; the tool counts the others. Wikidata comes last: it asks for the items that the extract of OpenStreetMap names and adds short descriptions, other names, the website, a picture and how well known a place is. It never adds a place. The pictures are files of Wikimedia Commons, which takes only ten questions a minute, so that a large city needs a quarter of an hour. Each picture has a license of its own, and whoever shows it has to name the author and the license next to it. The data of Wikidata are under [CC0](https://creativecommons.org/publicdomain/zero/1.0/), the data of OpenStreetMap are © OpenStreetMap contributors and under the [ODbL](https://www.openstreetmap.org/copyright).

The service checks a delivery and publishes it when somebody with the permission `publish` asks for it. The same works from the command line, without the web server:

```sh
ConnectionStrings__Catalog="Host=…" dotnet Gkp.Platform.dll publish --source overture --region vienna
```

An import derives the facts of the places it touches. After an update of the service with other rules, `dotnet Gkp.Platform.dll resolve` does so for all places.

## License

Copyright © 2026 COCOAR e.U. All rights reserved. This is not open source software: see [LICENSE](LICENSE).
