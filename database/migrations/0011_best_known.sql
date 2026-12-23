-- Many questions want the best known places first: those that start with one or two letters, those in an area, all of a kind.
-- With an index in the order of the answer the search stops after the first ones instead of sorting ten thousands.

-- With all that decides whether a place belongs to the answer, so that no other place is read.
create index place_known on catalog.place (prominence desc, id) include (search_text, operating_status, category, position)
  where merged_into is null and not withdrawn and position_doubt is null;

create index place_kind_known on catalog.place (category, (position_doubt is not null), prominence desc, id)
  where merged_into is null and not withdrawn;
