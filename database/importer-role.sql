-- Rights of an import tool: it delivers into the intake and cannot touch the catalog.
-- Run as the owner of the database, for a login role that exists already, and again after an update that adds tables:
--   psql -v importer=gkp_importer -f importer-role.sql
grant usage on schema intake to :"importer";
grant select, insert, update on intake.batch to :"importer";
grant select, insert on intake.record to :"importer";
-- For a tool that fetches what the service asks for.
grant select, insert, update on intake.tool to :"importer";
grant select, insert, update, delete on intake.region to :"importer";
grant select, update (started_at, finished_at, delivery, failure) on intake.job to :"importer";
