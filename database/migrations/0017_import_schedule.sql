-- When each source is fetched again, as people set it, and what a delivery says about itself.

-- The latest row of a source counts. Without one the settings of the service do.
create table intake.schedule (
  id bigint generated always as identity primary key,
  source_key text not null references catalog.source,
  -- Between two deliveries of the same region.
  days int not null check (days > 0),
  -- Nothing of the source is fetched, not even for a new region.
  paused boolean not null,
  -- The hours in which an import may begin, by the clock of the zone. The same twice for the whole day.
  opens time not null,
  closes time not null,
  -- An IANA time zone, so that the hours stay the same in summer.
  zone text not null,
  actor text not null,
  at timestamptz not null
);

create index schedule_source on intake.schedule (source_key, id desc);

-- Somebody can also ask for one source, of one region or of all that are kept up to date.
alter table intake.choice
  alter column region drop not null,
  add column source_key text references catalog.source,
  add constraint choice_about check (source_key is null and region is not null or source_key is not null and action = 'now');

-- What the tool left out and why, line by line. It knows that only once everything is read.
alter table intake.batch add column report text[];
alter table catalog.batch add column report text[];
