-- Which regions are kept up to date, and who fetches them. A person chooses, the service decides what is due and asks for one
-- delivery at a time, and an import tool that runs all the time makes it. Without such a tool the questions stay unanswered, and
-- nothing else changes.

-- The regions the tool can fetch. It replaces them when its source has others.
create table intake.region (
  key text primary key check (key ~ '^[a-z][a-z0-9-]*$'),
  name text not null,
  -- ISO 3166-1. Several when a region has more than one country, none when it belongs to no list.
  countries text[] not null default '{}',
  -- A part of its country, such as a state. Otherwise it is the whole country.
  part boolean not null,
  area geometry(multipolygon, 4326) not null
);

-- What people decided about a region. The latest one counts. Places stay when a region is switched off.
create table intake.choice (
  id bigint generated always as identity primary key,
  region text not null,
  action text not null check (action in ('on', 'off', 'now')),
  actor text not null,
  at timestamptz not null default now()
);

create index choice_region on intake.choice (region, id desc);

-- A delivery the service asks for. What became of it is in the batch that was made from it.
create table intake.job (
  id bigint generated always as identity primary key,
  region text not null,
  source_key text not null references catalog.source,
  created_at timestamptz not null,
  started_at timestamptz,
  finished_at timestamptz,
  -- The batch of the intake. It is gone once the service has taken it over.
  delivery bigint,
  failure text,
  check (finished_at is null or (delivery is null) <> (failure is null))
);

-- One at a time: an import needs much memory, and the sources ask for patience.
create unique index job_open on intake.job ((true)) where finished_at is null;

create index job_region on intake.job (region, source_key, id desc);
create unique index job_delivery on intake.job (delivery);

-- The tool that fetches for the service, and when it was last there.
create table intake.tool (
  single boolean primary key default true check (single),
  version text not null,
  seen_at timestamptz not null
);
