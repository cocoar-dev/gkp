-- A search looks for the landmarks that a part of its text names: the well-known places with exactly this name.
-- The engine decides from which prominence on a place is one. The index has some more, so that the rule can change.
create index place_landmark on catalog.place using gin (search_keys)
  where merged_into is null and not withdrawn and prominence >= 0.5;
