-- 003_learning.sql: what a person's confirm teaches (ARCHITECTURE section 4). All of it is the person's own, except the profile of a built-in chain.
create table line_fixes (
  user_id uuid not null references users on delete cascade, shop_id uuid not null references shops on delete cascade,
  raw_norm text not null, item_id uuid, name text not null,
  kind text not null check (kind in ('item','discount','deposit','deposit_return')),   -- the kinds of receipt_lines (R13)
  seen int not null default 1, last_at timestamptz not null,
  primary key (user_id, shop_id, raw_norm),
  foreign key (item_id, user_id) references items (id, user_id) on delete set null (item_id)   -- only to the person's own item (DATA-03)
);
create table token_fixes (
  user_id uuid not null references users on delete cascade, shop_id uuid not null references shops on delete cascade,
  wrong text not null, "right" text not null, seen int not null default 1,
  last_at timestamptz not null,                                  -- the page sorts by it, like line_fixes
  primary key (user_id, shop_id, wrong, "right")
);
create table shop_profiles (            -- layout features only, never item text
  shop_id uuid primary key references shops on delete cascade,
  profile jsonb not null, version int not null, from_receipts int not null, updated_at timestamptz not null
);
create index shop_signs_source on shop_signs (source_receipt) where source_receipt is not null;    -- signs go with their receipt
-- the frame of the receipt as the parser saw it: a profile is rebuilt from the last 20 receipts, and the raw reading is cleared after 90 days. No item text, no amount.
alter table receipts add column layout jsonb;
-- who set the shop as it stands, as receipt_lines.origin does for a line: signs are never learned from a shop of the AI (R11)
alter table receipts add column shop_origin text check (shop_origin in ('parser','ai','person'));
