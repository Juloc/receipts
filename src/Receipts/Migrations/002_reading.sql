-- 002_reading.sql: what the reading keeps. The queue is base's (table jobs, kind receipt.read); only the raw result of a run is the app's.
create table read_runs (
  id uuid primary key, receipt_id uuid not null, user_id uuid not null,
  rung text not null, engine text not null, certainty real, ms int not null,
  lines jsonb, result jsonb,                           -- lines: what the reader gave; result: outcome and reason codes; both cleared after 90 days (R22)
  created_at timestamptz not null,
  foreign key (receipt_id, user_id) references receipts (id, user_id) on delete cascade
);
create index read_runs_receipt on read_runs (receipt_id, created_at);
create index read_runs_age on read_runs (created_at) where lines is not null;
