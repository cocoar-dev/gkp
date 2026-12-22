# GKP

Geographic data management and processing platform.

## Build

Needs the .NET SDK of [global.json](global.json), the Rust toolchain of [rust-toolchain.toml](rust-toolchain.toml), Node.js 22 with pnpm, and Docker for the integration tests. The commands are in [AGENTS.md](AGENTS.md).

## Import

An optional tool delivers places of Overture Maps and OpenStreetMap into the schema `intake`, with a role that has the rights of [importer-role.sql](database/importer-role.sql). The service checks and publishes them.

```sh
export GKP_IMPORT_CONNECTION="Host=…"
dotnet run --project tools/Gkp.Import -c Release -- overture --region vienna
dotnet run --project tools/Gkp.Import -c Release -- osm --region vienna
```

Any other region needs `--bbox west,south,east,north`, and for OpenStreetMap `--file` with an extract (`.osm.pbf`) that covers it. Opening hours of OpenStreetMap are only taken over when they are understood completely; the tool counts the others. The data of OpenStreetMap are © OpenStreetMap contributors and under the [ODbL](https://www.openstreetmap.org/copyright).

## License

Copyright © 2026 COCOAR e.U. All rights reserved. This is not open source software: see [LICENSE](LICENSE).
