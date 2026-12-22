-- The catalog and the intake of the import tools.
--
-- intake   Written by import tools. Nothing in it is published.
-- catalog  Written by the platform only, one change at a time (see CatalogWriter).
create extension if not exists postgis;
create extension if not exists pg_trgm;

create schema catalog;
create schema intake;

-- Every change of the catalog gets one revision. Consumers store it with a place they picked.
create table catalog.revision (
  id bigint generated always as identity primary key,
  created_at timestamptz not null default now(),
  actor text not null,
  action text not null,
  note text
);

create table catalog.source (
  key text primary key check (key ~ '^[a-z][a-z0-9_-]{1,30}$'),
  name text not null,
  license text not null,
  license_url text,
  attribution text,
  -- Whether its data may be handed on in an export. Nobody checked is not the same as allowed.
  redistribution text not null default 'unchecked' check (redistribution in ('unchecked', 'allowed', 'share_alike', 'forbidden'))
);

insert into catalog.source (key, name, license, license_url, attribution) values
  ('overture', 'Overture Maps Places', 'CDLA-Permissive-2.0, Apache-2.0 and CC0-1.0 by record',
   'https://docs.overturemaps.org/attribution/', 'Overture Maps Foundation, overturemaps.org'),
  ('osm', 'OpenStreetMap', 'ODbL-1.0', 'https://www.openstreetmap.org/copyright', '© OpenStreetMap contributors');

-- One place that can be visited at one location. The row holds the published facts; they are derived from
-- the entries and records of the place and of the places merged into it, and change only together with them.
create table catalog.place (
  id uuid primary key,
  created_revision bigint not null references catalog.revision,
  revision bigint not null references catalog.revision,
  withdrawn boolean not null default false,
  merged_into uuid,
  -- A merged place always points to a place that is not merged itself. The foreign key below checks this for
  -- both sides of concurrent changes, so chains and cycles cannot exist under any isolation level.
  is_root boolean not null generated always as (merged_into is null) stored,
  target_is_root boolean generated always as (case when merged_into is not null then true end) stored,
  name text not null,
  category text not null,
  position geography(point, 4326) not null,
  operating_status text not null default 'unknown'
    check (operating_status in ('operational', 'temporarily_closed', 'permanently_closed', 'unknown')),
  facts jsonb not null,
  conflicts text[] not null default '{}',
  curated boolean not null default false,
  prominence real not null default 0,
  search_keys text[] not null,
  search_text text not null,
  unique (id, is_root),
  constraint place_merged_into_root foreign key (merged_into, target_is_root) references catalog.place (id, is_root),
  constraint place_not_merged_into_itself check (merged_into <> id)
);

create index place_position on catalog.place using gist (position) where merged_into is null and not withdrawn;
-- Boxes of a map are planar. A geography box has great circles as edges and would lose places next to them.
create index place_position_planar on catalog.place using gist ((position::geometry)) where merged_into is null and not withdrawn;
-- An import must recognize what a person took out of the catalog.
create index place_withdrawn on catalog.place using gist (position) where merged_into is null and withdrawn;
create index place_search on catalog.place using gin (search_text gin_trgm_ops) where merged_into is null and not withdrawn;
create index place_category on catalog.place (category) where merged_into is null and not withdrawn;
create index place_merged_into on catalog.place (merged_into) where merged_into is not null;
create index place_conflicts on catalog.place (id) where conflicts <> '{}' and merged_into is null and not withdrawn;

-- What a place looked like before a revision changed it.
create table catalog.place_history (
  place_id uuid not null references catalog.place,
  from_revision bigint not null references catalog.revision,
  until_revision bigint not null references catalog.revision,
  withdrawn boolean not null,
  merged_into uuid,
  facts jsonb not null,
  primary key (place_id, from_revision)
);

create function catalog.keep_place_history() returns trigger language plpgsql as $$
begin
  insert into catalog.place_history (place_id, from_revision, until_revision, withdrawn, merged_into, facts)
  values (old.id, old.revision, new.revision, old.withdrawn, old.merged_into, old.facts);
  return new;
end $$;

create trigger place_history after update on catalog.place for each row
  -- One revision may update a place twice, first its state and then its facts. Only the first one sees what was before.
  when (old.revision <> new.revision)
  execute function catalog.keep_place_history();

create function catalog.refuse_delete() returns trigger language plpgsql as $$
begin
  raise exception 'A place is withdrawn, not deleted: its ID stays resolvable.' using errcode = 'restrict_violation';
end $$;

create trigger place_is_never_deleted before delete on catalog.place for each statement execute function catalog.refuse_delete();

-- While A was merged into B, choosing B may have meant A.
create table catalog.place_merge (
  id bigint generated always as identity primary key,
  merged uuid not null references catalog.place,
  target uuid not null references catalog.place,
  from_revision bigint not null references catalog.revision,
  until_revision bigint references catalog.revision
);

create unique index place_merge_current on catalog.place_merge (merged) where until_revision is null;
create index place_merge_target on catalog.place_merge (target);

-- One value entered by a person for one attribute of a place.
create table catalog.entry (
  id uuid primary key,
  place_id uuid not null references catalog.place deferrable initially deferred,
  attribute text not null,
  value jsonb not null,
  pinned boolean not null default false,
  valid_until timestamptz,
  -- The values of the sources the person saw, as a list per source. A source that later says something else causes a conflict.
  known jsonb not null default '{}',
  -- Where the person has it from, which is not the same as who entered it.
  origin_url text,
  origin_note text,
  observed_on date,
  recorded_by text not null,
  recorded_revision bigint not null references catalog.revision,
  retracted_by text,
  retracted_revision bigint references catalog.revision,
  check ((retracted_by is null) = (retracted_revision is null))
);

create unique index entry_current on catalog.entry (place_id, attribute) where retracted_revision is null;
create index entry_place on catalog.entry (place_id);

-- A sealed copy of what an import tool delivered. The tool cannot change it any more.
create table catalog.batch (
  id bigint generated always as identity primary key,
  intake_id bigint not null unique,
  source_key text not null references catalog.source,
  release text not null,
  region text not null,
  area geometry(geometry, 4326) not null,
  retrieved_at timestamptz not null,
  sealed_at timestamptz not null default now(),
  sealed_by text not null,
  record_count int not null,
  -- While publishing, the import runs or waits for its turn, also across a restart of the service.
  status text not null check (status in ('checked', 'blocked', 'publishing', 'published', 'rejected')),
  findings jsonb not null default '[]',
  result jsonb,
  decided_by text,
  decision_note text,
  published_revision bigint references catalog.revision,
  -- Why the last attempt to publish it changed nothing.
  failure text,
  check ((status = 'published') = (published_revision is not null))
);

create index batch_region on catalog.batch (source_key, region, published_revision desc) where status = 'published';

create index batch_publishing on catalog.batch (id) where status = 'publishing';

-- Only kept for open batches and the last ones published.
create table catalog.batch_record (
  batch_id bigint not null references catalog.batch,
  external_id text not null,
  claims jsonb not null,
  confidence real,
  content_hash bytea not null,
  primary key (batch_id, external_id)
);

-- What a source currently says, and which place it says it about.
create table catalog.record (
  id bigint generated always as identity primary key,
  source_key text not null references catalog.source,
  external_id text not null,
  region text not null,
  -- Null when the record describes no place of the catalog.
  place_id uuid references catalog.place deferrable initially deferred,
  claims jsonb not null,
  confidence real,
  content_hash bytea not null,
  batch_id bigint not null references catalog.batch,
  -- The first batch of its region without this record. Missing means neither closed nor withdrawn.
  missing_since bigint references catalog.batch,
  link_kind text check (link_kind in ('created', 'matched', 'manual')),
  -- A person decided so. Holds as long as the record describes the same thing.
  dismissed boolean not null default false,
  -- Who and when for both, the link and the dismissal. Without a name it was the import.
  link_by text,
  link_revision bigint references catalog.revision,
  link_rules text,
  link_evidence jsonb,
  -- The source uses the identifier for another place now, or describes the place under another identifier.
  -- What it said until then stays with the place.
  superseded_revision bigint references catalog.revision,
  check ((place_id is null) = (link_kind is null)),
  check (dismissed = (place_id is null)),
  check (superseded_revision is null or missing_since is not null)
);

create unique index record_current on catalog.record (source_key, external_id) where superseded_revision is null;

create index record_place on catalog.record (place_id) where place_id is not null;
create index record_region on catalog.record (source_key, region);

-- A decision only a person can take: whether a record describes a place that is in the catalog already, or whether it
-- still describes the same one. Until then a new record has a place of its own: a duplicate does less harm than a gap.
create table catalog.review (
  id bigint generated always as identity primary key,
  record_id bigint not null references catalog.record,
  kind text not null check (kind in ('match', 'continuity')),
  evidence jsonb not null,
  -- For continuity: the new claims, which do not count before the decision.
  proposed jsonb,
  proposed_confidence real,
  proposed_hash bytea,
  proposed_batch_id bigint references catalog.batch,
  opened_revision bigint not null references catalog.revision,
  decision text check (decision in ('link', 'create', 'keep', 'dismiss', 'obsolete')),
  decided_by text,
  decided_revision bigint references catalog.revision,
  check ((decision is null) = (decided_revision is null))
);

create unique index review_open on catalog.review (record_id) where decision is null;

create view catalog.coverage as
  select distinct on (source_key, region)
    source_key, region, release, area, record_count, retrieved_at, id as batch_id, published_revision
  from catalog.batch
  where status = 'published'
  order by source_key, region, published_revision desc;

create table intake.batch (
  id bigint generated always as identity primary key,
  source_key text not null,
  release text not null,
  region text not null,
  area geometry(geometry, 4326) not null,
  tool text not null,
  retrieved_at timestamptz not null default now(),
  -- Set last. Without it the delivery is incomplete.
  completed_at timestamptz,
  record_count int,
  check ((completed_at is null) = (record_count is null))
);

create table intake.record (
  batch_id bigint not null references intake.batch on delete cascade,
  external_id text not null,
  claims jsonb not null,
  confidence real,
  primary key (batch_id, external_id)
);
