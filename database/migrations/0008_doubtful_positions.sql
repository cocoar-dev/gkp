-- Some sources have places where nobody ever was: a museum in a suburb that is only the memory of a visit. The engine
-- judges the places that no person and no source with people on site confirms, see `doubt` in gkp-core.
alter table catalog.place
  add column confirmed boolean not null default false,
  add column position_doubt text check (position_doubt in ('address', 'only_name', 'namesake')),
  -- The names without the town, only of places that are compared by them: `Example Museum, Town` is the `Example Museum`.
  add column core_names text[] not null default '{}';

-- An import looks up the names of places that it has just written. With a list of pending entries the planner would avoid the index.
create index place_core_names on catalog.place using gin (core_names) with (fastupdate = off)
  where merged_into is null and not withdrawn and core_names <> '{}';

-- The places with the same postcode say where it is.
create index place_postcode on catalog.place ((facts #>> '{address,value,country}'), (facts #>> '{address,value,postcode}'))
  where merged_into is null and not withdrawn;
