# Run the service

GKP is one container and needs PostgreSQL with PostGIS, nothing else. Each [release](https://github.com/cocoar-dev/gkp/releases) has an image for linux/amd64, `ghcr.io/cocoar-dev/gkp:<version>`. The image is private: whoever has the permission that the [license](../LICENSE) asks for gets access to it, and signs in with `docker login ghcr.io` before the first start.

## Start

```yaml
services:
  gkp:
    image: ghcr.io/cocoar-dev/gkp:<version>
    environment:
      ConnectionStrings__Catalog: Host=db;Database=gkp;Username=gkp;Password=…
      Auth__Authority: https://id.example
      Auth__Audience: gkp
    ports: ["127.0.0.1:8080:8080"]
    depends_on: [db]
  db:
    image: imresamu/postgis:18-3.6.1-alpine3.23
    environment: { POSTGRES_DB: gkp, POSTGRES_USER: gkp, POSTGRES_PASSWORD: … }
    volumes: ["db:/var/lib/postgresql"]
volumes: { db: }
```

The service creates and updates its tables when it starts. It refuses to start without an identity provider, except in development.

Behind a proxy that ends TLS it needs `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, to know its own address and that of the browser. Do not let anybody reach the service past the proxy then.

## Settings

The service reads `data/configuration.json` next to it and then the environment, where `__` separates the parts: `Auth__Audience` is `{ "Auth": { "Audience": … } }`.

| Setting | Default | Meaning |
|---|---|---|
| `ConnectionStrings__Catalog` | | PostgreSQL with PostGIS |
| `Load__Parallel` | 16 | Requests that run at the same time |
| `Load__Waiting` | 100 | Requests that wait for their turn. More are refused with `503` and `Retry-After`. |
| `Load__TimeoutSeconds` | 10 | How long a question may take, waiting included |
| `Logging__LogLevel__Default` | `Information` | What the log contains |

A single caller gets at most three quarters of the turns, so that one program cannot keep the others out.

### Map

The streets come from [OpenFreeMap](https://openfreemap.org), so the browser of a user asks its server for them. The pictures of places come from Wikimedia Commons in the same way.

| Setting | Meaning |
|---|---|
| `Map__TilesUrl` | A TileJSON with vector tiles in the [schema of OpenMapTiles](https://openmaptiles.org/schema/) |
| `Map__GlyphsUrl` | The letters of its names, with `{fontstack}` and `{range}`. The fonts are Noto Sans Regular and Noto Sans Italic. |

### Regions

When the [chosen regions](administration.md#regions) are fetched again, as long as nobody changed the [schedule](administration.md#runs) of the source in the administration. `0` days mean that it is paused.

| Setting | Default | Meaning |
|---|---|---|
| `Imports__OvertureDays` | 30 | Days between two deliveries of Overture Maps |
| `Imports__OsmDays` | 14 | The same for OpenStreetMap |
| `Imports__WikidataDays` | 90 | The same for Wikidata |
| `Imports__NightFromHour`, `Imports__NightUntilHour` | 21, 4 | The hours in UTC in which they are fetched |

## Sign-in

Any provider of OpenID Connect will do.

| Setting | Meaning |
|---|---|
| `Auth__Authority` | The address of the provider |
| `Auth__Audience` | What a token for this service is issued for |
| `Auth__ClientId`, `Auth__ClientSecret` | The client with which people sign in to the user interface. The provider leads back to `/auth/callback`. Without it the service takes bearer tokens only. |
| `Auth__Scope` | `openid profile` without it. Add `offline_access` for sessions that last and permissions that follow changes. |
| `Auth__OwnPage` | `true` for the sign-in page of GKP, see below |

A session ends when nobody has used it for 30 days, or after 8 hours when the provider gives no refresh token. It survives a restart: the database keeps it, sealed with a key that only the cookie of the browser holds.

[Assistants](assistants.md#set-up-the-sign-in-for-assistants) have settings of their own.

### Codes by e-mail and passkeys

With [Modgud](https://github.com/cocoar-dev/modgud) as the provider and `Auth__OwnPage=true`, the user interface asks for a code by e-mail or a passkey itself. It still leads to the page of the provider for a password and everything else. The service passes the code or the passkey on, and the browser never gets a token.

In Modgud this needs the native passwordless grants of the realm, and for the client:

- the grants `authorization_code`, `refresh_token`, `urn:cocoar:otp` and `urn:cocoar:passkey`,
- the capability `cap:trusted-forwarder`. Modgud limits the attempts of each address, and the service tells it which one the browser has. The service also limits the attempts itself, so that a flood of them does not use up what the client may ask.
- the host name of the user interface as the RP ID for passkeys.

A passkey can be set up in the first 15 minutes after signing in.

## Permissions

The identity provider grants them, in the claim that `Auth__PermissionClaim` names (`permission`) or in `resource_access` for `Auth__Audience`:

| Permission | Value | Setting | What it allows |
|---|---|---|---|
| `read` | `gkp:read` | `Auth__Permissions__Read` | To search and read the catalog. Every other permission includes it. |
| `suggest` | `gkp:suggest` | `Auth__Permissions__Suggest` | To report what is wrong at a place |
| `edit` | `gkp:edit` | `Auth__Permissions__Edit` | To change places and to decide about reports and matching. Includes `suggest`. |
| `publish` | `gkp:publish` | `Auth__Permissions__Publish` | To choose regions, and to check and publish imports |
| `admin` | `gkp:admin` | `Auth__Permissions__Admin` | To see how the service is, who uses it and what was done. It changes no place, and no other permission includes it. |

A change at the provider holds with the next token. For the user interface that takes a minute at most when the provider gives refresh tokens: while somebody works, the service asks once a minute what that person may do, and ends the session of a locked account. While the provider does not answer, the last permissions hold, for 8 hours at most. Without refresh tokens they hold until the session ends.

### Show who has access

| Setting | Meaning |
|---|---|
| `Auth__PeopleAddress` | The page of the provider on which people, groups and permissions are managed. The administration links to it. |
| `Auth__Directory__App` | With Modgud: the identifier of the application there. Without it the administration only knows who used the service. |
| `Auth__Directory__ClientId`, `Auth__Directory__ClientSecret` | A service account for its management API with the permissions `app-scope:read`, `oauth-authorization:read` and `oauth-authorization:revoke`. Its client has to be bound to the application. |

## Health and backup

| Address | Answer |
|---|---|
| `/health/live` | The process runs |
| `/health/ready` | `200` when the database answers and is up to date, otherwise `503` |
| `/health/data` | Whether the imported data are too old. Needs the permission `read`. |

| Setting | Default | Meaning |
|---|---|---|
| `Health__MaxAgeDays` | 60 | Beyond this age the data of a region should be imported again. A source that is [fetched](#regions) more rarely gets 14 days more than its interval. A newer region of the same source around it counts too. |
| `Health__MaxBackupAgeHours` | 26 | Beyond this age the last good backup is too old |

The service makes no backup itself. Whatever runs it, such as `pg_dump`, tells the service about it with a row in `operation.backup` after each run, also after a failed one:

```sql
insert into operation.backup (succeeded, size_bytes, note) values (true, 734003200, null);
insert into operation.backup (succeeded, note) values (false, 'No space left');
```

`finished_at` is now unless the row says otherwise. A role of its own needs `usage` on the schema `operation` and `insert` on the table. The [administration](administration.md#state) says when a backup is missing.

## Update

Make a backup, change the tag of the image and start it again. The service updates the database itself, before it answers anything. With millions of places this can take several minutes, so do not stop it meanwhile. An older version may not run on a newer database, so the way back is the backup.

With an import tool, update its container too, and run [importer-role.sql](../database/importer-role.sql) again: new tables need new rights.

When the notes of a release say that the rules changed, derive the facts of all places anew. An import only does so for the places it touches:

```sh
docker compose exec gkp dotnet Gkp.Platform.dll resolve
```
