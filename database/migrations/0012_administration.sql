-- What an administrator sees: who uses the service, whether there is a backup, and what was done.

-- Who uses the service. Nothing here says from where somebody came or what they asked for.
create schema access;

create table access.caller (
  -- The identifier of the sign-in. Names change.
  identifier text primary key,
  -- The last one a token had. Null as long as none had one, as with a service.
  name text,
  -- At the last use.
  permissions text[] not null,
  -- Came at least once with a browser or as an agent. The days that say so are deleted.
  interactive boolean not null,
  first_at timestamptz not null,
  last_at timestamptz not null
);

create table access.use (
  identifier text not null references access.caller,
  way text not null check (way in ('web', 'agent', 'api')),
  -- What the token was issued to. Null for the session of a browser.
  client text,
  -- In UTC.
  day date not null,
  requests bigint not null,
  last_at timestamptz not null,
  unique nulls not distinct (identifier, way, client, day)
);

create index use_day on access.use (day);

-- What happens around the service. It only reads this.
create schema operation;

-- Whoever runs the backup adds a row after each run, also after a failed one.
create table operation.backup (
  id bigint generated always as identity primary key,
  finished_at timestamptz not null default now(),
  succeeded boolean not null,
  size_bytes bigint check (size_bytes >= 0),
  note text
);

-- Batches that were rejected before have none, because nobody noted it.
alter table catalog.batch
  add column rejected_at timestamptz,
  add constraint batch_rejected check (rejected_at is null or status = 'rejected');

-- The place a change was about, as the person named it. Null for a change of many places.
alter table catalog.revision add column place_id uuid references catalog.place;

-- For the changes until now, each statement reads its tables once.
-- A new place and a correction: the entry may be one of a place that was merged into the corrected one at that time.
update catalog.revision v set place_id = coalesce(m.target, e.place_id)
from (
  select recorded_revision as revision, place_id from catalog.entry
  union
  select retracted_revision, place_id from catalog.entry where retracted_revision is not null) e
  left join catalog.place_merge m
    on m.merged = e.place_id and m.from_revision < e.revision and (m.until_revision is null or m.until_revision > e.revision)
where v.id = e.revision and v.action in ('create', 'edit');

-- Places that were merged into the merged one before move along, and for them another merge ended with this change.
update catalog.revision v set place_id = m.merged
from catalog.place_merge m
where v.id = m.from_revision and v.action = 'merge'
  and not exists (select from catalog.place_merge before where before.merged = m.merged and before.until_revision = m.from_revision);

update catalog.revision v set place_id = m.merged
from catalog.place_merge m where v.id = m.until_revision and v.action = 'unmerge';

update catalog.revision v set place_id = state.id
from (select id, revision from catalog.place union all select place_id, from_revision from catalog.place_history) state
where v.id = state.revision and v.action in ('withdraw', 'reinstate');

update catalog.revision v set place_id = r.place_id
from catalog.review w join catalog.record r on r.id = w.record_id
where v.id = w.decided_revision and w.decision <> 'obsolete' and v.action = 'review';
