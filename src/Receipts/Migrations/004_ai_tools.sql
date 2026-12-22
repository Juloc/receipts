-- 004_ai_tools.sql: the bin of receipts (base Bin: deleted_at, 30 days) and what an AI change keeps to be undone (decision 28).
alter table receipts add column deleted_at timestamptz;
create index receipts_bin on receipts (deleted_at) where deleted_at is not null;

-- a receipt in the bin is gone for everybody, its owner included: every read through this function leaves it out
create or replace function visible_receipts(p uuid) returns setof receipts language sql stable as $$
  select r.* from receipts r
  where r.deleted_at is null and (r.user_id = p or exists (select 1 from receipt_shares s where s.receipt_id = r.id and s.person_id = p))
$$;

-- a reading was asked for ("Fertig", or a reread) and has not written yet: a restore queues it again only then; an unfinished capture stays one
alter table receipts add column read_due boolean not null default false;

-- "the same file" is computed at the upload: only a source of a live receipt counts, so the same bytes can be a new receipt's original while the first is in the bin, and count again once it is restored
drop index receipt_sources_dup;
create index receipt_sources_same on receipt_sources (user_id, sha256);

alter table receipts drop constraint receipts_confirmed_by_check;
alter table receipts add constraint receipts_confirmed_by_check check (confirmed_by in ('person','auto','ai'));

create table receipt_ai_changes (          -- the state of a receipt before one AI write, whole, so the undo restores it exactly
  id uuid primary key, receipt_id uuid not null, user_id uuid not null,
  kind text not null check (kind in ('create','head','lines','confirm','accept','reread')), tool text not null,
  before jsonb,                            -- {"head": the row, "lines": [the rows]}; null: the AI made the receipt
  version_after int not null,              -- the version this write made (a reread: the one the reading wrote); undo only while it is current
  created_at timestamptz not null, undone_at timestamptz,
  foreign key (receipt_id, user_id) references receipts (id, user_id) on delete cascade
);
create index receipt_ai_changes_open on receipt_ai_changes (receipt_id, user_id, created_at desc) where undone_at is null;
