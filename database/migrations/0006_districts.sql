-- A search looks around the districts that a part of its text names, however little known they are: `pubs in Example Town`.
drop index catalog.place_landmark;
create index place_landmark on catalog.place using gin (search_keys)
  where merged_into is null and not withdrawn and (prominence >= 0.5 or category = 'district');
