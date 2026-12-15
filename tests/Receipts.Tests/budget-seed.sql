-- Rows for the page budget test (PageBudgetTests): run once, before the pages are asked, with the id of the test person as $1.
-- Made-up data only (SEC-06). What the seed holds: 10 000 receipts over the last 1500 days, each with two lines, and 120 more that all stand on the first day of the current month,
-- so the list ("/") holds a full page of 50 on any day of the month (the first week alone would hold fewer); a page that asks in a loop or draws everything is red.
-- Besides them: one receipt that is being read (b1), with its largest capture (10 pdf originals), for the pages /capture/{id} and /r/{id}, and one receipt with the most lines the editor allows
-- (b2, 300 lines), so the budget of the editor (P5) is measured with the biggest receipt (the test asks both by their ids).
-- One statement (the test sends the file as one command): the receipts, then their lines from what was inserted.
with r as (
insert into receipts (id, user_id, state, source, shop_text, day, sort_day, currency, total, reasons, created_at, updated_at)
select gen_random_uuid(), $1, case when g % 7 = 0 then 'to_check' else 'confirmed' end, 'manual', 'Shop ' || (g % 40), case when g > 10000 then date_trunc('month', current_date)::date else current_date - (g % 1500) end, case when g > 10000 then date_trunc('month', current_date)::date else current_date - (g % 1500) end, 'EUR', 3.00, '{}', now(), now()
from generate_series(1, 10120) g
returning id, user_id),
own as (
insert into receipts (id, user_id, state, source, shop_text, sort_day, reasons, created_at, updated_at)
values ('00000000-0000-7000-8000-0000000000b1', $1, 'reading', 'photo', null, current_date, '{}', now(), now()),
       ('00000000-0000-7000-8000-0000000000b2', $1, 'to_check', 'manual', 'Shop with 300 lines', current_date, '{}', now(), now())),
f as (
insert into files (id, user_id, owner_key, name, media_type, declared_type, size, sha256, created_at)
select ('00000000-0000-7000-8000-0000000000' ||  lpad(g::text, 2, '0'))::uuid, $1, 'receipt:00000000-0000-7000-8000-0000000000b1', 'scan-' || g || '.pdf', 'application/pdf', 'application/pdf', 1000, sha256(convert_to('budget-' || g, 'UTF8')), now()
from generate_series(1, 10) g),
s as (
insert into receipt_sources (id, receipt_id, user_id, position, file_id, sha256)
select gen_random_uuid(), '00000000-0000-7000-8000-0000000000b1', $1, g - 1, ('00000000-0000-7000-8000-0000000000' ||  lpad(g::text, 2, '0'))::uuid, sha256(convert_to('budget-' || g, 'UTF8')) from generate_series(1, 10) g)
insert into receipt_lines (id, receipt_id, user_id, position, kind, name, quantity, amount, origin)
select gen_random_uuid(), r.id, r.user_id, p.pos, 'item', 'Item ' || p.pos, 1, 1.50, 'person'
from r, (values (0), (1)) as p(pos)
union all
select gen_random_uuid(), '00000000-0000-7000-8000-0000000000b2'::uuid, $1, g, 'item', 'Item ' || g, 1, 1.50, 'person' from generate_series(0, 299) g;
