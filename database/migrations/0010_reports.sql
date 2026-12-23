-- What people report about places. A report is no change of the catalog: it has no revision, and it never waits for a change that runs.
create schema inbox;

create table inbox.report (
  id bigint generated always as identity primary key,
  -- A place of the catalog, not merged when it was reported. No foreign key, because its check would wait until a change that merges
  -- the place is over, which can take minutes. The report is inserted from the row of the place, and a place is never deleted.
  place_id uuid not null,
  -- What the place looked like then.
  place_revision bigint not null references catalog.revision,
  topic text not null check (topic in ('closed', 'opening_hours', 'position', 'other')),
  text text,
  -- The identifier of the sign-in, by which people find their own reports. Names change.
  reporter text not null,
  reporter_name text not null,
  reported_at timestamptz not null,
  status text not null default 'open' check (status in ('open', 'done', 'declined')),
  check (topic <> 'other' or text is not null)
);

create index report_open on inbox.report (id) where status = 'open';
create index report_place on inbox.report (place_id);
create index report_reporter on inbox.report (reporter, id);

-- Every decision stays, also when the report is opened again.
create table inbox.report_decision (
  id bigint generated always as identity primary key,
  report_id bigint not null references inbox.report,
  status text not null check (status in ('open', 'done', 'declined')),
  note text,
  -- The change of the place that settled the report.
  revision bigint references catalog.revision,
  decided_by text not null,
  decided_at timestamptz not null,
  check (revision is null or status = 'done')
);

create index report_decision_report on inbox.report_decision (report_id, id);
