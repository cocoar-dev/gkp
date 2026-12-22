-- Rights of an import tool: it delivers into the intake and cannot touch the catalog.
-- Run once as the owner of the database, for a login role that exists already:
--   psql -v importer=gkp_importer -f importer-role.sql
grant usage on schema intake to :"importer";
grant select, insert, update on intake.batch to :"importer";
grant select, insert on intake.record to :"importer";
