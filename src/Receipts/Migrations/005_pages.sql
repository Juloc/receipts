-- 005_pages.sql: the page pictures of an original, who made and changed a receipt, and who put it in the bin.

-- one picture per page of an original: photos upright and without metadata, PDF pages drawn. The owner is the source's (foreign key); the pictures go with their source.
-- A row with width 0 means "tried, no picture can be made of it", so it is not tried again.
create table receipt_pages (
  source_id uuid not null references receipt_sources (id) on delete cascade,
  page smallint not null check (page >= 0),
  width int not null check (width >= 0),
  height int not null check (height >= 0),
  webp bytea not null,
  primary key (source_id, page)
);

-- who made a receipt, who changed it last (and which person), and who put it in the bin; null for rows older than this
alter table receipts add column created_by text check (created_by in ('person','ai'));
alter table receipts add column updated_by text check (updated_by in ('person','ai','reading'));
alter table receipts add column updated_user uuid references users on delete set null;
alter table receipts add column deleted_by text check (deleted_by in ('person','ai'));
-- a person has changed what stands on the receipt since it was read, so reading it again would write over their work
alter table receipts add column hand_changed boolean not null default false;
-- receipts from before: a line or the shop a person wrote says the same
update receipts r set hand_changed = true
where r.shop_origin = 'person' or exists (select 1 from receipt_lines l where l.receipt_id = r.id and l.user_id = r.user_id and l.origin = 'person');
