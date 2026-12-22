-- People ask for a branch by its name and its street, so the search compares both with one index.
create function catalog.address_text(facts jsonb) returns text language sql immutable parallel safe
return coalesce(facts #>> '{address,value,street}', '') || ' ' || coalesce(facts #>> '{address,value,postcode}', '')
  || ' ' || coalesce(facts #>> '{address,value,locality}', '');

-- With an index for each of them the planner reads all places on any `Street` before it looks at their names.
drop index catalog.place_search;
create index place_search on catalog.place using gin (search_text gin_trgm_ops, catalog.address_text(facts) gin_trgm_ops)
  where merged_into is null and not withdrawn;
