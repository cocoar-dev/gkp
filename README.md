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

The streets on the map come from [OpenFreeMap](https://openfreemap.org), so the browser of a user asks its server for them. `Map__TilesUrl` and `Map__GlyphsUrl` change the source: a TileJSON with vector tiles in the [schema of OpenMapTiles](https://openmaptiles.org/schema/), and the letters of its names with `{fontstack}` and `{range}`. The fonts are Noto Sans Regular and Noto Sans Italic.

## Search what is open

`GET /api/v1/places` finds places, and `GET /api/v1/places/{id}/hours` tells the hours of one. Both take a moment, so that "which pubs near here are open at 18:00?" is one question:

```
/api/v1/places?category=pub&lat=48.2&lon=16.37&radius=800&at=2026-12-26T18:00&opening=open
```

| Parameter | Meaning |
|---|---|
| `at` | `now`, or a date and time without a zone, which is local to each place. Every hit then has `opening`. |
| `opening` | Only for the search: the states to keep, of `open`, `closed` and `unknown`, separated by commas. Without `at` it means now. |

`opening` has the local time `at`, the `status`, and `changesAt`: when an open place closes or a closed one opens. `changesAt` is missing when nobody can say, for example because a day without known hours lies in between, and when nothing changes within the next 7 days. The hours of most places are not known. They are `unknown`, never `closed`, and `opening=open` leaves them out.

## Agents

Agents ask the catalog through the [Model Context Protocol](https://modelcontextprotocol.io) at `/mcp` (Streamable HTTP, without sessions), with the rights and the limits of the HTTP API. They only read:

| Tool | Answer |
|---|---|
| `search_places` | Places by name, kind, address or area, and which of them are open at a moment |
| `get_place` | What is known about a place, and what is not |
| `get_opening_hours` | When a place is open, day by day, and whether it is at a moment |
| `list_categories` | The categories, groups and features that the search accepts |
| `get_coverage` | The regions and sources of the catalog, and how old they are |

`/mcp` takes bearer tokens only, never the session of the user interface. A client without a token learns from the answer where to sign in: `/.well-known/oauth-protected-resource/mcp` names `Auth__Authority`, the address of `/mcp` and the scopes to ask for.

| Setting | Meaning |
|---|---|
| `Auth__Agents__Address` | The address of `/mcp` as agents reach it, such as `https://catalog.example/mcp`. A token issued for it opens `/mcp` and nothing else. Without this setting agents need a token for `Auth__Audience`. |
| `Auth__Agents__Scope` | The scopes for agents. Without it those of `Auth__Scope`. |

The identity provider has to

- publish its metadata, support PKCE with `S256`, and either let clients register themselves or know them already,
- let these clients ask for the scopes, and put the permission into the access token,
- issue the token for the address that the client sends as `resource` ([RFC 8707](https://www.rfc-editor.org/rfc/rfc8707)), or for `Auth__Audience`.

Behind a proxy that ends TLS, the service needs `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` to name its own address correctly, as for the sign-in of people. A service account sends the token it got from the provider. In development without a provider, `/mcp` serves this computer only and needs the header `X-GKP-Request: 1`, as every `POST` to the API:

```sh
npx @modelcontextprotocol/inspector --cli http://localhost:5180/mcp --transport http --header "X-GKP-Request: 1" --method tools/list
```

## Sign-in

`Auth__ClientId` and `Auth__ClientSecret` name the client with which people sign in to the user interface. They do so on the page of the identity provider, which leads back to `/auth/callback`.

With [Modgud](https://github.com/cocoar-dev/modgud) as the provider and `Auth__OwnPage=true`, the user interface asks for a code by e-mail or a passkey itself. Its page still leads to the one of the provider, for a password and everything else. The service passes the code or the passkey on, and the browser never gets a token. In Modgud this needs the native passwordless grants of the realm, and for the client:

- the grants `authorization_code`, `refresh_token`, `urn:cocoar:otp` and `urn:cocoar:passkey`,
- the capability `cap:trusted-forwarder`. Modgud limits the attempts of each address, and the service tells it which one the browser has. Behind a proxy it knows that only with `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`. It also limits the attempts itself, so that a flood of them does not use up what the client may ask.
- the host name of the user interface as the RP ID for passkeys.

A session ends when nobody has used it for 30 days, or after 8 hours when the provider gives no refresh token (`offline_access` in `Auth__Scope`). It survives a restart: the database keeps it, sealed with a key that only the cookie of the browser holds. A passkey can be set up in the first 15 minutes after signing in.

## Permissions

The identity provider grants them, in the claim that `Auth__PermissionClaim` names (`permission`) or in `resource_access` for `Auth__Audience`:

| Permission | Value | Setting | What it allows |
|---|---|---|---|
| `read` | `gkp:read` | `Auth__Permissions__Read` | To search and read the catalog. Every other permission includes it. |
| `suggest` | `gkp:suggest` | `Auth__Permissions__Suggest` | To report what is wrong at a place |
| `edit` | `gkp:edit` | `Auth__Permissions__Edit` | To change places and to decide about reports and reviews. Includes `suggest`. |
| `publish` | `gkp:publish` | `Auth__Permissions__Publish` | To check and publish imports |
| `admin` | `gkp:admin` | `Auth__Permissions__Admin` | To see how the service is, who uses it and what was done. It changes no place, and no other permission includes it. |

A change at the provider holds with the next token. For the user interface that takes a minute at most when `Auth__Scope` contains `offline_access` and the provider gives refresh tokens: while somebody works, the service asks once a minute what that person may do, and ends the session of a locked account. While the provider does not answer, the last permissions hold, for 8 hours at most. Without refresh tokens they hold until the session ends.

## Administration

With the permission `admin`, these endpoints say what somebody who looks after the service needs to know:

| Endpoint | Answer |
|---|---|
| `GET /api/v1/admin/state` | Versions, size, the last backup, the age of the imported data, the load, and as `concerns` what needs attention |
| `GET /api/v1/admin/callers` | Who used the service in the last 30 days, and in which way: `web`, `agent` or `api` |
| `GET /api/v1/admin/activity` | What was done, the newest first. `actor` and `kind` filter it, and `before` takes the `next` of an answer to go on. What a report says is only shown with `edit` as well. |
| `GET /api/v1/admin/directory` | Who has access, in which groups, and which assistants people connected. Only with Modgud. |
| `DELETE /api/v1/admin/connections/{id}` | Ends the connection of an assistant. Its tokens stop to count at once. |

The service counts the requests of each caller by day and deletes the numbers after 90 days. Of a connected assistant it keeps the name of the client and when it was last used, for as long. It keeps no IP address, no path and nothing of what somebody looked for.

| Setting | Meaning |
|---|---|
| `Auth__PeopleAddress` | The page of the identity provider on which people, groups and permissions are managed. The user interface links to it. |
| `Auth__Directory__App` | With Modgud as the provider: the identifier of the application there. Without it the administration only knows who used the service. |
| `Auth__Directory__ClientId`, `Auth__Directory__ClientSecret` | A service account for its management API with the permissions `app-scope:read`, `oauth-authorization:read` and `oauth-authorization:revoke`. Its client has to be bound to the application. |
| `Health__MaxAgeDays` | Beyond this age (60) the data of a region should be imported again. |
| `Health__MaxBackupAgeHours` | Beyond this age (26) the last good backup is too old. |

### Backup

The service makes no backup itself. Whatever runs it, such as `pg_dump`, tells the service about it with a row in `operation.backup` after each run, also after a failed one:

```sql
insert into operation.backup (succeeded, size_bytes, note) values (true, 734003200, null);
insert into operation.backup (succeeded, note) values (false, 'No space left');
```

`finished_at` is now unless the row says otherwise. Without any row the service has the concern `backup_missing`. A role of its own needs `usage` on the schema `operation` and `insert` on the table.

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
