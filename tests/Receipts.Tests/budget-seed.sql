-- Rows for the page budget test (PageBudgetTests): run once, before the pages are asked, with the id of the test person as $1.
-- Made-up data only (SEC-06). 10 000 receipts over the last 1500 days (so this month holds a few hundred), each with two lines, so a page that asks in a loop or draws everything is red.
-- One statement (the test sends the file as one command): the receipts, then their lines from what was inserted.
with r as (
insert into receipts (id, user_id, state, source, shop_text, day, sort_day, currency, total, reasons, created_at, updated_at)
select gen_random_uuid(), $1, case when g % 7 = 0 then 'to_check' else 'confirmed' end, 'manual', 'Shop ' || (g % 40), current_date - (g % 1500), current_date - (g % 1500), 'EUR', 3.00, '{}', now(), now()
from generate_series(1, 10000) g
returning id, user_id)
insert into receipt_lines (id, receipt_id, user_id, position, kind, name, quantity, amount, origin)
select gen_random_uuid(), r.id, r.user_id, p.pos, 'item', 'Item ' || p.pos, 1, 1.50, 'person'
from r, (values (0), (1)) as p(pos);
