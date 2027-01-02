# HTTP API

Everything the user interface does goes through `/api/v1`, and other programs use the same. The service describes it itself as OpenAPI at `/api/v1/openapi.json`, for everybody who may read.

## Sign in

Send a bearer token that the identity provider issued for `Auth__Audience`, with the [permission](operation.md#permissions) the endpoint needs:

```sh
curl -H "Authorization: Bearer $TOKEN" "https://catalog.example/api/v1/places?q=museum"
```

A browser with a session needs the header `X-GKP-Request: 1` for every change.

## Search

```
GET /api/v1/places?category=pub&lat=48.2&lon=16.37&radius=800&at=2026-12-26T18:00&opening=open
```

| Parameter | Meaning |
|---|---|
| `q` | A name, a kind of place, [an address](find.md#search) or a combination, at most 200 characters |
| `category`, `feature` | Keys of `/api/v1/reference`, separated by commas. A category can also be a group. |
| `lat`, `lon` | Orders by distance and adds `metres` |
| `radius` | Only within this distance in metres, at most 100000 |
| `bbox` | Only in this area: `west,south,east,north` in degrees |
| `at` | `now`, or a date and time without a zone, which is local to each place. Every hit then has `opening`. |
| `opening` | Only hits in these states: `open`, `closed`, `unknown`, separated by commas. Without `at` it means now. |
| `includeClosed` | `true` also gives places that closed down |
| `limit` | 50 without it, at most 200 |

A search needs a text or an area. The answer says with `truncated` whether there is more, and with `coverage` what an empty answer is worth: `covered`, `partly`, `none`, or `unknown` without an area. Only `covered` means that the catalog should know what is there.

A hit with `positionDoubtful` may be somewhere else. Do not put it on a map or into a route.

## Places

| Endpoint | Answer |
|---|---|
| `GET /places/{id}` | Everything about a place, each fact with its origin |
| `GET /places/{id}/hours` | The hours day by day, `from` one day `until` another. Without them the next 7 days. |
| `POST /places/resolve` | Up to 200 places by identifier: `{ "items": [{ "id": "…", "revision": 17 }] }` |
| `GET /reference` | Categories, groups, features, sources with their licenses, and the imported regions |

### Keep an identifier

An identifier is never deleted and never used again. What became of it is in `resolution`:

| `resolution` | Meaning |
|---|---|
| `active` | The place |
| `redirected` | It was merged. `place` is the remaining one. Keep your identifier. |
| `ambiguous` | It is from the time when two places were merged that are separate again. Choose from `candidates`. |
| `withdrawn` | The entry should not have existed |
| `unknown_id` | There never was such a place |

Store the `revision` of the answer in which somebody chose the place, and send it with the identifier. It settles most ambiguous cases.

### Opening hours

`opening` has the local time `at`, the `status`, and `changesAt`: when an open place closes or a closed one opens. `changesAt` is missing when nobody can say, for example because a day without known hours lies in between, and when nothing changes within the next 7 days.

The hours of most places are not known. They are `unknown`, never `closed`.

Public holidays are known for places in Austria, Denmark, England and Wales, Germany, Iceland, Norway and the east of the United States. On a day that is a holiday only in some German states, places without a statement about it are `unknown`. `holidaysKnown` says whether they were considered.

### Pictures and licenses

`image` has the author and the license of a picture. Name both next to it. `/reference` has the license and the attribution of each source.

## Change something

| Endpoint | Permission |
|---|---|
| `POST /places/{id}/reports` | `suggest` |
| `POST /places`, `PUT /places/{id}/entries`, `POST /places/{id}/merge` and others | `edit` |
| `GET /intake`, `POST /intake/{id}/seal`, `POST /batches/{id}/publish` | `publish` |
| `GET /regions`, `GET /regions/map` (GeoJSON), `PUT /regions/{region}` with `{ "on": true }`, `POST /regions/{region}/refresh` | `publish` |
| `GET /runs` with `source`, `region`, `state`, `limit` and `before`, `POST /runs` with `{ "source": "osm", "region": "austria" }`, or without a region for all of them | `publish` |
| `GET /schedule`, `PUT /schedule/{source}` with `{ "days": 14, "paused": false, "from": "22:00", "until": "05:00", "zone": "Europe/Vienna" }` | `publish` |
| `GET /admin/state`, `/admin/callers`, `/admin/activity`, `/admin/directory` | `admin` |

A change of a place sends the `expectedRevision` it is based on. If somebody was faster, the answer is `409` with the code `revision_changed`: read the place again and decide anew.

## Errors

Every error is a problem ([RFC 9457](https://www.rfc-editor.org/rfc/rfc9457)) with a `code`:

| Status | `code` | What to do |
|---|---|---|
| 400 | `invalid` | `detail` says what is wrong |
| 401 | `unauthenticated` | Get a new token |
| 403 | `forbidden` | The permission is missing |
| 404 | `not_found` | |
| 409 | `conflict`, `revision_changed` | Read again |
| 429 | `rate_limited` | Wait for the seconds in `Retry-After` |
| 503 | `unavailable` | The service is busy or starts. Wait for `Retry-After`. |

New fields may be added at any time. Ignore what you do not know.
