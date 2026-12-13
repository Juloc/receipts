-- 002_reading.sql
create table read_jobs (
  id uuid primary key, receipt_id uuid not null, user_id uuid not null,
  rung text not null check (rung in ('text','ocr','paperless_text','ai_text','ai_image')),
  state text not null check (state in ('queued','running','done','failed')),
  lease uuid, lease_until timestamptz,                -- every write is fenced by the lease it took
  attempts smallint not null default 0, next_at timestamptz not null,
  step text, error_code text, created_at timestamptz not null,
  foreign key (receipt_id, user_id) references receipts (id, user_id) on delete cascade
);
create unique index read_jobs_one_live on read_jobs (receipt_id) where state in ('queued','running');
create index read_jobs_next on read_jobs (rung, next_at) where state in ('queued','running');
create table read_runs (
  id uuid primary key, receipt_id uuid not null, user_id uuid not null,
  rung text not null, engine text not null, certainty real, ms int not null,
  lines jsonb, result jsonb,                           -- cleared after 90 days (R22)
  created_at timestamptz not null,
  foreign key (receipt_id, user_id) references receipts (id, user_id) on delete cascade
);
create index read_runs_age on read_runs (created_at) where lines is not null;
