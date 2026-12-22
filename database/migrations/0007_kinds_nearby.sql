-- `Pubs in Example Town` looks for the places of a kind around a district. By the kind alone or by the position alone,
-- a large city has ten thousands of them.
create extension if not exists btree_gist;
create index place_kind on catalog.place using gist (category, position) where merged_into is null and not withdrawn;
