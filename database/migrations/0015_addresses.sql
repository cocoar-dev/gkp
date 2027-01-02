-- People know a hotel or a meeting point only by its address. The letters of `9 High Street` are in hundred thousands of addresses,
-- so each number of a street is a key together with the start of each word: `9high`, `9stre`. Umlauts and their spelling with an `e`
-- are the same here. The keys only find candidates, and the engine decides which of them are at the address.
create function catalog.address_doors(street text) returns text[] language sql immutable parallel safe
return (
  select array_agg(distinct number[1] || word[1])
  from (select translate(replace(replace(replace(replace(lower(street), 'ß', 'ss'), 'ae', 'a'), 'oe', 'o'), 'ue', 'u'), 'äöüàáâåèéêëìíîòóôøùúûç', 'aouaaaaeeeeiiioooouuuc') as text) s,
    regexp_matches(s.text, '\m(\d{1,5})', 'g') number, regexp_matches(s.text, '\m([[:alpha:]]{2,4})', 'g') word);

create index place_doors on catalog.place using gin (catalog.address_doors(facts #>> '{address,value,street}'))
  where merged_into is null and not withdrawn;
