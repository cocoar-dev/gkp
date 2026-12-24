# GKP

A catalog of places that brings together what several sources know, and lets people correct it. It finds *“a pub near here that is open on Boxing Day at six”*, says where each fact is from, and never takes “nobody knows” for “no”.

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/img/home-dark.webp">
  <img src="docs/img/home-light.webp" alt="The start page of GKP: a map of a sample city with a card to search on it, and below it kinds of places to choose from">
</picture>
</p>

- **Search** by name, kind, street or area, in English and German, with typing errors, and by what is open at any moment.
- **Care**: edit places with an origin for every value, settle contradictions between sources, answer the reports of others, merge doubles.
- **Import** places of Overture Maps, OpenStreetMap and Wikidata, checked before they are published. What people entered always counts more.
- **Assistants** such as Claude ask the catalog through the Model Context Protocol, with the rights of the person who uses them.
- **Administration** shows the state of the service, who uses it and how good the data are.

It runs as one container with PostgreSQL and any provider of OpenID Connect.

GKP is an alpha: things may still change between versions. The [notes of a release](https://github.com/cocoar-dev/gkp/releases) say what to act on.

## Documentation

| | |
|---|---|
| Using it | [Find a place](docs/find.md) · [Look after places](docs/care.md) · [Administration](docs/administration.md) · [Assistants](docs/assistants.md) |
| Running it | [Run the service](docs/operation.md) · [Import data](docs/import.md) · [HTTP API](docs/api.md) |
| Working on it | [Development](docs/development.md) · [Rules for contributions](AGENTS.md) |

## License

Copyright © 2026 COCOAR e.U. All rights reserved. This is not open source software: see [LICENSE](LICENSE).
