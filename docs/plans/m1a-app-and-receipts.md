# Milestone 1a: the app, its repository, and receipts by hand (plan, 2026-12-12)

The first of three slices of milestone 1 (1a this, 1b photos and files, 1c sharing). Architecture: [../ARCHITECTURE.md](../ARCHITECTURE.md) sections 2 and 5; pages: [../PAGES.md](../PAGES.md) (chosen: Belege A, Beleg A); decisions: [../DECISIONS.md](../DECISIONS.md).

## Done when

- The app lives in `~/projects/receipts`; `Juloc/receipts` exists on GitHub, **private**, with `main` (the generated app, untouched) and `dev`; the slice is on branch `m1a` from `dev`, pushed, not merged (the chief checks and merges).
- A signed-in person makes a receipt by hand, edits head and lines, sees the sums box with the difference and the reasons, accepts a difference, confirms, and deletes it. The list shows it by day (Belege A).
- Person B never sees, opens, changes or deletes A's receipt (pages and services), tested.
- `base/tools/check.sh` (through `devq nice -n 10`) is green; the pages are within their budget.
- The chief has looked at both pages at 375 px and 1440 px, light and dark.

## Steps (one commit each)

1. **Create the app** into an empty scratch folder, then move it into the project folder:
   `cd ~/projects/base && git fetch --tags && scripts/new-app.sh receipts ~/projects/receipts-gen --title "Belege" --pre` (it must pick `v2.0.0-dev.70` or newer; say which). Accent: the default; the owner has not chosen a colour. Then move every generated file and folder from `receipts-gen` into `~/projects/receipts` (which already holds `docs/`, `probe/`, `HANDOVER.md`, `.claude/`): where both have a file, keep ours in `docs/` and put the generated one beside it only if it is a different file (`docs/DECISIONS.md`: put our 15 decisions under the generated head). Delete the empty `receipts-gen`. Add `probe/` and `.claude/` to `.gitignore` (the probe is another agent's running work: **never touch `probe/`**). Move `HANDOVER.md` to `docs/history/handover-2026-11-27.md`. Check every file for private things (C-06): no host, no real name, no token.
2. **Repository:** `git init -b main` in `~/projects/receipts`, first commit = the generated app plus our docs, `gh repo create Juloc/receipts --private --source . --push`, then `git switch -c dev && git push -u origin dev`, then `git switch -c m1a`.
3. **Remove the example feature** (the start app's items, its pages, services, texts, migrations, walkthrough and budget seed lines), keep the settings page with base's cards. The app must build and start with an empty menu entry "Belege".
4. **Migration `001_receipts.sql`:** exactly the tables `shops`, `shop_signs`, `receipts`, `receipt_sources`, `items`, `receipt_lines`, `receipt_shares`, `booking_links` and their indexes from ARCHITECTURE section 2 (001), unchanged; plus the SQL function `visible_receipts(p uuid)` returning `setof receipts`: own rows or rows with a `receipt_shares` row for `p`. 002 to 005 come in later slices.
5. **Money logic** in `Logic/Receipts/`, pure and tested:
   - `Amounts.Parse(string)`: culture-free (R1): the last `,` or `.` followed by exactly 1 or 2 digits at the end is the decimal mark; other separators are thousands; `"1,29"`, `"1.29"`, `"1.234,56"`, `"1,234.56"`, `"-0,50"` parse; `"1,2,3"` and letters fail.
   - `Sums.Of(lines, total, subtotal, rounding)` → line total, difference, and the reason codes: `sum_differs`, `no_total`, `no_lines`, `no_shop`, `no_day`.
   - `Fingerprint.Of(receipt, lines)`: SHA-256 over kind, quantity, amount of each line in position order, plus total and currency; **never names or item ids** (R12).
6. **Services** in `Service/Receipts/` (one class per operation; every statement names the owner; reads only through `visible_receipts`):
   - `ReadReceipts` (list): input month (yyyy-MM), state filter (`all|to_check|reading|failed`), search text, cursor; rows `{id, shop, day, sort_day, total, currency, line count, state, shared}`; keyset by `(sort_day desc, id)`; at most 50; plus the day sums for the days on the page (one statement, same batch).
   - `ReadReceipt`: head, lines in order, the sums result, the reasons, `can_write`, `version`.
   - `CreateReceipt`: an empty receipt by hand (`source='manual'`, `state='to_check'`, `sort_day = today`), returns its id.
   - `SaveReceipt`: head and all lines in one write; input carries `version`; a stale version is `Result` error `receipt.changed` ("Der Beleg wurde inzwischen geändert"); bumps `version`; a change that alters the fingerprint of a confirmed receipt sets it back to `to_check` (and clears `accepted_difference`); `origin='person'` for every line written here; checks: quantity ≠ 0, amounts parse, at most 300 lines, name ≤ 200 characters, currency `^[A-Z]{3}$`.
   - `AcceptDifference`: stores the current difference as `accepted_difference` with the current fingerprint.
   - `ConfirmReceipt`: under `select … for update` of the receipt: refuse while a reason other than `sum_differs` stands; `sum_differs` passes only when `accepted_difference` equals the difference and the fingerprint matches; sets `state='confirmed'`, `confirmed_by='person'`, `confirmed_at`, `fingerprint`.
   - `DeleteReceipt` (`Danger.Dangerous`): owner only; in one transaction: read the receipt's `file_id`s and delete each through base's file store (none exist yet in 1a, but write the path now, R9), then delete the receipt.
   Marks: `[Tool]` on `ReadReceipts`, `ReadReceipt`; `[NoTool("…")]` on the writes for now (decided later).
7. **Pages** (texts in `Texts/de.txt` and `en.txt`):
   - `/` **Belege A** as in `designer/src/live/receipts/belege-a.html` of Juloc/ui-designer branch `receipts-drafts` (the owner's choice): search, month stepper, state chips, rows grouped by day with the day sum, the action bar ("Von Hand" now; "Foto" and "Datei" come in 1b and are not shown yet). Built from base's `Table`/`DayList`/`Chips`/`PeriodStepper`/`ActionBar` (read `/base/catalog`; no CSS of its own beyond `Assets/app.css` unless a part is missing: then name it in the report).
   - `/r/{id}` **Beleg A** as `beleg-a.html`: wide two columns (the original column shows "Noch kein Bild" until 1b), phone tabs "Bon" and "Positionen" (opening on "Positionen"); head fields; lines as one form (works without script, PAGE-01; with script a line can be added and removed in place); the sums box with reasons and "Differenz akzeptieren"; the bar: "Bestätigen" primary, "⋯" with "Löschen" (a confirm page). "Nochmal lesen", "Mit KI lesen", "Teilen" are not shown in 1a. A person with read-only access sees no form.
8. **Tests** (only what protects and pure logic): `Amounts` cases above; `Sums` reasons; `Fingerprint` ignores names and item ids, changes with an amount; `SaveReceipt` refuses a stale version; `ConfirmReceipt` refuses an open difference and accepts an accepted one; B gets 404 for A's receipt on `/r/{id}`, on save, confirm, accept and delete, and A's receipt is not in B's list.
9. **Walkthrough and budget:** the page budget seed and the walkthrough list name the two pages; check with `devq nice -n 10 base/tools/check.sh` (C-25: only the result and failing lines).

## Not in this slice

Photos, files, camera, sharing dialog (1b, 1c); reading, queue (milestone 2); booking links (6). No new package. No change to `base/`.

## For the builder

Work only in `~/projects/receipts` (never in `probe/`) and the scratch folder `receipts-gen`. Commit as `Juloc <25334456+Juloc@users.noreply.github.com>`, each message ending `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`. `git diff` before each push. Heavy jobs only through `devq nice -n 10`; probe containers labelled `agent.chat=receipts` and removed. Stop and report on an unexplained error.
