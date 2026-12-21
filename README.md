# GKP

Geographic data management and processing platform.

## Build

Needs the .NET SDK of [global.json](global.json), the Rust toolchain of [rust-toolchain.toml](rust-toolchain.toml), Node.js 22 with pnpm, and Docker for the integration tests. The commands are in [AGENTS.md](AGENTS.md).

## Import

An optional tool delivers places of Overture Maps into the schema `intake`, with a role that has the rights of [importer-role.sql](database/importer-role.sql). The service checks and publishes them.

```sh
GKP_IMPORT_CONNECTION="Host=…" dotnet run --project tools/Gkp.Import -c Release -- overture --region vienna
```

## License

Copyright © 2026 COCOAR e.U. All rights reserved. This is not open source software: see [LICENSE](LICENSE).
