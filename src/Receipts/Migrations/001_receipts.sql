-- 001_receipts.sql
create table shops (
  id uuid primary key,
  user_id uuid references users on delete cascade,   -- null: a built-in chain (shared); else the person's own shop (a practice, a private seller)
  name text not null, chain_key text,                 -- chain_key only for built-in chains, e.g. 'rewe'
  created_at timestamptz not null,
  unique (id, user_id)
);
create table shop_signs (               -- how a shop is recognised in a header; learned signs are the person's own
  id uuid primary key, shop_id uuid not null references shops on delete cascade,
  user_id uuid references users on delete cascade,    -- null: built-in
  kind text not null check (kind in ('name','vat')),  -- never an address or phone: a header of an invoice can be the buyer's own
  value_norm text not null, source_receipt uuid       -- the receipt it was learned from; deleted with it (below)
);
create unique index shop_signs_once on shop_signs (coalesce(user_id,'00000000-0000-0000-0000-000000000000'), kind, value_norm);
create table receipts (
  id uuid primary key, user_id uuid not null references users on delete cascade,
  state text not null check (state in ('reading','to_check','confirmed','failed')),
  version int not null default 1,                     -- bumped on every write; a job or a page writes only with the version it read
  kind text not null default 'receipt' check (kind in ('receipt','invoice','order')),
  shop_id uuid references shops, shop_text text,
  day date, time time, sort_day date not null,        -- sort_day = coalesce(day, upload day): the list's key never null (LIST-01)
  currency char(3) not null default 'EUR' check (currency ~ '^[A-Z]{3}$'),
  total numeric(12,2), subtotal numeric(12,2), rounding numeric(12,2), paid numeric(12,2),  -- paid: the card or cash amount printed
  receipt_no text, payment text,
  source text not null check (source in ('photo','upload','share','paperless','manual')),
  reader text check (reader in ('text','ocr','paperless_text','ai_text','ai_image','manual')),
  certainty real check (certainty between 0 and 1), reasons text[] not null default '{}',   -- why it waits, as fixed codes
  accepted_difference numeric(12,2),                  -- a difference the person accepted; valid only while fingerprint matches (R4)
  fingerprint bytea,                                  -- SHA-256 of the money: kinds, quantities, amounts, total (never names or item ids, R12)
  confirmed_at timestamptz, confirmed_by text check (confirmed_by in ('person','auto')),
  created_at timestamptz not null, updated_at timestamptz not null,
  unique (id, user_id)
);
create index receipts_list on receipts (user_id, sort_day desc, id);
create index receipts_state on receipts (user_id, state, sort_day desc, id);
create index receipts_dupe on receipts (user_id, shop_id, day, total);
create table receipt_sources (
  id uuid primary key, receipt_id uuid not null, user_id uuid not null,
  position smallint not null check (position >= 0), file_id uuid not null unique,
  page smallint, sha256 bytea not null,
  unique (receipt_id, position),
  foreign key (receipt_id, user_id) references receipts (id, user_id) on delete cascade
);
create unique index receipt_sources_dup on receipt_sources (user_id, sha256, coalesce(page,0));
create table items (                    -- the person's own catalogue (decision 10)
  id uuid primary key, user_id uuid not null references users on delete cascade,
  name text not null, name_norm text not null, category text,
  unique (user_id, name_norm), unique (id, user_id)
);
create table receipt_lines (
  id uuid primary key, receipt_id uuid not null, user_id uuid not null,
  position smallint not null check (position >= 0),
  kind text not null check (kind in ('item','discount','deposit','deposit_return')),   -- R13
  raw text, name text not null, item_id uuid,
  quantity numeric(12,3) not null default 1 check (quantity <> 0), unit text,
  pack_qty numeric(12,3), pack_unit text,             -- R19: the pack on the line, apart from the name
  unit_price numeric(12,4), amount numeric(12,2) not null,
  discount_of smallint, source_index smallint,
  certainty real check (certainty between 0 and 1),
  origin text not null check (origin in ('parser','ai','person')),   -- who wrote this line as it stands (learning, section 4)
  unique (receipt_id, position),
  foreign key (receipt_id, user_id) references receipts (id, user_id) on delete cascade,
  foreign key (item_id, user_id) references items (id, user_id)
);
create index receipt_lines_item on receipt_lines (user_id, item_id);
create index receipt_lines_search on receipt_lines using gin (to_tsvector('german', name));
create table receipt_shares (           -- DATA-03
  receipt_id uuid not null references receipts on delete cascade, person_id uuid not null references users on delete cascade,
  can_write boolean not null default false, primary key (receipt_id, person_id)
);
create index receipt_shares_person on receipt_shares (person_id);
create table booking_links (            -- only the receipt's owner links, to their own bookings (section 6)
  id uuid primary key, receipt_id uuid not null, user_id uuid not null,
  booking_id text not null,
  used_amount numeric(12,2) not null,                 -- how much of this booking pays this receipt
  booking_amount_seen numeric(12,2) not null,         -- the booking's amount when linked (R6)
  state text not null check (state in ('proposed','confirmed','rejected','gone')),
  score real, created_at timestamptz not null, confirmed_at timestamptz,
  unique (receipt_id, booking_id),
  foreign key (receipt_id, user_id) references receipts (id, user_id) on delete cascade
);
create index booking_links_booking on booking_links (user_id, booking_id) where state = 'confirmed';

-- The receipts a person may see: their own, and those shared with them (DATA-03, R15). Every read of a receipt goes through this function.
create function visible_receipts(p uuid) returns setof receipts language sql stable as $$
  select r.* from receipts r
  where r.user_id = p or exists (select 1 from receipt_shares s where s.receipt_id = r.id and s.person_id = p)
$$;
