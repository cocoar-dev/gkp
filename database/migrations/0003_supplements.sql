-- A supplement describes places of other sources, which name them by its identifiers. It never creates a place, and
-- where it says nothing there may still be places.
alter table catalog.source add column supplements boolean not null default false;

insert into catalog.source (key, name, license, license_url, attribution, redistribution, supplements) values
  ('wikidata', 'Wikidata', 'CC0-1.0', 'https://creativecommons.org/publicdomain/zero/1.0/', 'Wikidata', 'allowed', true);

-- A record of a supplement can have no place without anybody having decided so.
alter table catalog.record drop constraint record_check1;
alter table catalog.record add constraint record_dismissed check (not dismissed or place_id is null);

create or replace view catalog.coverage as
  select distinct on (b.source_key, b.region)
    b.source_key, b.region, b.release, b.area, b.record_count, b.retrieved_at, b.id as batch_id, b.published_revision, s.supplements
  from catalog.batch b join catalog.source s on s.key = b.source_key
  where b.status = 'published'
  order by b.source_key, b.region, b.published_revision desc;
