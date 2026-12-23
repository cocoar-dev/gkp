-- What people connected with the service, as the tokens name it. The provider does not know the name of every client.
create table access.connection (
  id text primary key,
  client text,
  last_at timestamptz not null
);
