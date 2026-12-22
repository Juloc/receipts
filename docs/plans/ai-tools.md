# Plan: Belege's AI tools (read, change, undo)

> **Replaced by what was built** (22 Dec 2026): more tools than this plan (read, search, create, change, confirm, reread, undo, delete to a bin, restore, learned things), in `Service/Ai/`; see ARCHITECTURE 6a and decisions 35 and 36. Kept as the record of the reasoning.

Branch `ai-tools` from `dev`. Decisions 8 and 17 (`docs/DECISIONS.md`), ARCHITECTURE sections 2 and 6a, base rules TOOL-01 to TOOL-06 (grep the number in `base/RULES.md`, never read it whole). Builder: Sonnet. After the build: the `review-light` skill (decision 17).

## 0. What base already gives (use it, copy nothing)

- **The tool door** `POST /api/mcp/v1`: a service with `[Tool]` is a tool, its name is the class name in snake case, its words stand in `src/Receipts/Texts/tools.en.txt` (a missing line stops the start).
- **The switch for writes** (TOOL-03, `ToolGate`): every write tool "asks first" by default and answers `approval_needed`. The person turns it on per tool on base's page `/settings/ai-tools` ("free" or "do it, tell me, let me undo"), or approves one call or one chat in the hub. This IS the switch of decision 17 for changes. Belege builds no switch of its own.
- **The record of every AI write** (TOOL-06): `c.Changed(kind, entity, id, before, after)`; base stores it in the write's transaction and shows it on `/settings/ai-activity` with before and after. `c.Recording` is true only for a call through the tool door.
- **Undo, the base contract** (`ServiceInfo.Undo`, checked at start): the undo is a `[Tool]` write that takes ONE `Guid`, the id the call names. Base shows its Undo button only for a call in the mode "do and tell". Decision 17 wants undo for EVERY AI change, so Belege also offers the same undo service on its own receipt page (section 4).
- Base's `ai_changes` rows are cleaned of secrets and cut at 16000 characters and are internal to base: they are for showing, not for restoring. So the exact before-state lives in Belege's own table (section 2).

## 1. Rules of the slice

1. An AI tool touches only the person's **own** receipts (`receipts.user_id = caller`), never a shared one, even with the right to write. Another person's id is "not found".
2. The two write tools refuse a call that is not recorded: `if (!c.Recording) return Error.Forbidden("tool.only", "Only through the tool door.")`. So a page or the JSON door can never mark a line as AI.
3. The AI confirms under exactly the rules of `ConfirmReceipt`. It can never accept a difference (`AcceptDifference` stays `[NoTool]`), never create or delete a receipt.
4. Decision 8 stays: a line with `origin = 'ai'` teaches nothing (note it in ARCHITECTURE section 4 for the learning slice).
5. Undo restores exactly, and only while nobody changed the receipt after the AI: the receipt's `version` must still be the version the AI write made. Otherwise `receipt.changed_since` and nothing is written.

## 2. Data: migration `src/Receipts/Migrations/NNN_ai_changes.sql` (NNN = the next free number when it is built, decision 18)

(Migrations are numbered in the order they are built, decision 18.)

```sql
alter table receipts drop constraint receipts_confirmed_by_check;
alter table receipts add constraint receipts_confirmed_by_check check (confirmed_by in ('person','auto','ai'));
create table receipt_ai_changes (          -- the state of a receipt before one AI write, whole, so undo restores exactly
  id uuid primary key, receipt_id uuid not null, user_id uuid not null,
  kind text not null check (kind in ('lines','confirm')), tool text not null,
  before jsonb not null,                    -- {"head":{...},"lines":[{...}]}, see below
  version_after int not null,               -- the receipt's version this AI write made; undo runs only while it is current
  created_at timestamptz not null, undone_at timestamptz,
  foreign key (receipt_id, user_id) references receipts (id, user_id) on delete cascade
);
create index receipt_ai_changes_open on receipt_ai_changes (receipt_id, user_id, created_at desc) where undone_at is null;
```

`before.head`: `state, version, reasons, accepted_difference, fingerprint (base64), confirmed_at, confirmed_by`. `before.lines`: every column of each `receipt_lines` row except `receipt_id` and `user_id` (`id, position, kind, raw, name, item_id, quantity, unit, pack_qty, pack_unit, unit_price, amount, discount_of, source_index, certainty, origin`). Numbers are written as text so no digit is lost. A `confirm` change stores `"lines": null` (the lines are not touched).
Housekeeping inside each AI write: delete the receipt's rows that are undone, and keep only its newest 20. The table has `user_id` and the composite foreign key, so the DATA-03 architecture test passes. Add the table to ARCHITECTURE section 2 in the same commit.

## 3. The tools

All in `src/Receipts/Service/Receipts/`, namespace `Receipts.Receipts`, records in `src/Receipts/Data/Receipts/AiToolRecords.cs`.

| Tool (class) | Kind | Permission | Input | Output |
|---|---|---|---|---|
| `receipts_list` (`ReceiptsList`), `[Tool(Main = true)]` | read, danger none | `receipts.read` | `ReceiptsListInput(string From, string To, string State = "confirmed", string? After = null)` | `ReceiptsListPage(Page<AiReceiptRow> Rows)` |
| `receipt_lines_change` (`ReceiptLinesChange`), `[Tool(Main = true)]` | write, routine, `Undo = typeof(ReceiptAiUndo)` | `receipts.write` | `ReceiptLinesChangeInput(Guid Id, int Version, IReadOnlyList<AiLineInput> Lines)` | `ReceiptChanged(Guid Id, int Version, string State, IReadOnlyList<string> Reasons)` |
| `receipt_confirm` (`ReceiptConfirm`), `[Tool(Main = true)]` | write, routine, `Undo = typeof(ReceiptAiUndo)` | `receipts.write` | `ReceiptAt(Guid Id, int Version)` (exists) | `ReceiptChanged` |
| `receipt_ai_undo` (`ReceiptAiUndo`), `[Tool]` | write, routine | `receipts.write` | `Guid` (the receipt) | `int` (the new version) |

Records: `AiReceiptRow(Guid Id, int Version, string State, DateOnly? Day, TimeOnly? Time, string Shop, decimal? Total, string Currency, IReadOnlyList<string> Reasons, IReadOnlyList<AiItem> Items)`, `AiItem(string Kind, string Name, decimal Quantity, string? Unit, decimal? UnitPrice, decimal Amount, string? Category, string Origin)`, `AiLineInput(string Kind, string Name, string Quantity, string UnitPrice, string Amount)`.

- **`receipts_list`** (ARCHITECTURE 6a, widened by decision 17): `From`/`To` are `yyyy-MM-dd`, at most 366 days apart; `State` is `confirmed` (default) or `to_check`, anything else is invalid (never `reading` or `failed`). Own receipts only: `from receipts r where r.user_id = $1` (NOT `visible_receipts`), newest `sort_day` first, cursor as in `ReadReceipts` (`Cursor.Encode(sort_day, id)`), 50 rows a page, lines in the same trip (`Batch`, lines `where receipt_id = any($ids) and user_id = $1`; category from `items` by `item_id`). It gives `Id` and `Version` because the write tools need them. Never a file, a share, a booking. New code, no reuse beyond `Cursor` and `Page<T>`. **Waits for base, see section 5.**
- **`receipt_lines_change`**: replaces ALL lines of one own receipt in state `to_check` or `confirmed` (as the form's save does); the head is not changed. Steps in one transaction: `ReceiptStore.LockAsync`, then refuse unless `row.Owner == c.UserId` (not found), version check (`receipt.changed`), state check (`receipt.not_ready` for `reading`/`failed`); read the full lines (`ReceiptStore.FullLinesAsync`, new); clean the input with the line part of `ReceiptInput.Clean`, moved out as `ReceiptInput.CleanLines(lines, Validator)` and used by both; origins by `AiLines.Origins` (below); write with `ReceiptStore.ReplaceLinesAsync` and `ReceiptStore.AfterLinesAsync` (both moved out of `SaveReceipt`, which then calls them: same sums, same fingerprint rule, a money change takes back an accepted difference and a confirmation); insert the `receipt_ai_changes` row (`kind = 'lines'`); `c.Changed("update", "receipt", id, before, after)` with shop, day, total and the lines (names and amounts) on each side.
- **`AiLines.Origins(before, after)`** (new pure logic, `src/Receipts/Logic/Receipts/AiLines.cs`): a new line that equals an old line in kind, name, quantity, unit price and amount (each old line used once) keeps that old line's `origin`, `item_id`, `unit`, pack and `raw`; every other line is `origin = 'ai'` with those fields null.
- **`receipt_confirm`**: the checks of `ConfirmReceipt` moved into `ReceiptStore.ConfirmableAsync(tx, id, row, ct)` returning the error or `(sums, print)`; both services call it. Then `ReceiptStore.ConfirmAsync(..., by: "ai", ...)` (exists), the `receipt_ai_changes` row (`kind = 'confirm'`), `c.Changed`. Own receipts only, as above. Already confirmed: `receipt.already_confirmed`, nothing written.
- **`receipt_ai_undo`**: locks the receipt (own only), takes the newest row of `receipt_ai_changes` with `undone_at is null`. None: `Error.NotFound("receipt.nothing_to_undo", ...)` (safe to run twice, as base's contract asks). `version_after <> row.Version`: `Error.Conflict("receipt.changed_since", ...)`. Else: for `lines`, delete the lines and insert `before.lines` exactly (ids, origins, all columns); for both kinds set the head fields of `before.head` back; `version = version + 1` (a version never goes back), `updated_at = now`; set `undone_at`. If the next older open row has `version_after = before.head.version`, set its `version_after` to the new version, so a chain of AI changes can be undone step by step. `c.Changed` when recording. Logic in `src/Receipts/Logic/Receipts/AiUndoStore.cs` (`SnapshotAsync`, `AddAsync`, `UndoAsync`), a pure `AiSnapshot` record with `ToJson`/`FromJson` in `src/Receipts/Data/Receipts/AiSnapshot.cs`.
- **Marks that change**: `ConfirmReceipt` and `SaveReceipt` keep `[NoTool]`, with new reasons ("the AI confirms through receipt_confirm", "the AI changes lines through receipt_lines_change"). `ReadReceipt`, `ReadReceipts`, `AcceptDifference`, `CreateReceipt`, `DeleteReceipt` stay as they are.
- `tools.en.txt`: one line per tool and per argument. `receipts_list` says the answer is private and must not be kept in a chat. `receipt_lines_change` says: send ALL lines, not only the changed ones; the person sees the change and can undo it.

## 4. The page (words and one button in existing places, no new page, no new layout)

- `ReadReceipt`: `ReceiptView` gets two optional members at the end, `string? ConfirmedBy = null` and `AiOpenChange? AiChange = null` (`AiOpenChange(string Kind, DateTimeOffset At)`): the newest open row whose `version_after` equals the receipt's version, only when the caller is the owner. One more column and one subquery in `HeadSql`, no extra trip.
- `ReceiptPage`, card "sums" (`Sums()`), in the existing notices:
  - confirmed with `ConfirmedBy == "ai"`: the text `receipt.is_confirmed_ai` ("Die KI hat den Beleg bestätigt.") instead of `receipt.is_confirmed`.
  - `AiChange` present: one more `Notice("")` with `receipt.ai_changed_lines` ("Die KI hat Positionen geändert, {0}.") or `receipt.ai_confirmed` and the existing `Button("receipt.ai_undo", ButtonKind.Outline) { FormId = FormId, Name = "act", Value = "ai_undo" }` ("Rückgängig"), the same pattern as the "accept" button there. `Post` runs `ReceiptAiUndo` with the receipt id for `act = ai_undo`; its errors show as the page shows `receipt.changed`.
  - lines with `origin == "ai"` and no open change: one muted sentence `receipt.ai_lines` ("{0} Positionen stammen von der KI.").
- Texts in `src/Receipts/Texts/de.txt` and `en.txt`, with the two error codes.
- **Not built, each needs the owner's picture first:** a mark on a single line in the editor, a mark in the receipts list, a before/after view inside Belege (base's `/settings/ai-activity` shows before and after), a list of older AI changes on the receipt.
- Settings: Belege's settings page gets no switch. If the page has an existing list of links, add one link to `/settings/ai-tools`; otherwise nothing.

## 5. Needs from base (told to the base chief chat; no stopgap, no copy)

1. **A per-person switch that turns an app's READ tools on, off by default** (ARCHITECTURE section 9, request 9). Base gates writes (TOOL-03) but a read tool runs for any token or hub call of the person. Decision 17 and 6a want "off until the person turns it on". `receipts_list` is built **only when base ships this**; then it uses base's switch and its refusal code. Remove the sentence "Until then: Belege's own switch" from ARCHITECTURE 6a and section 9.
2. **A "not kept" mark on a tool's answer** (same request). Until base has it, only the words in `tools.en.txt`; nothing is built for it here.
3. **Undo on "what my AI did" for every mode** (approved, chat, free), not only "do and tell", and a way for an app to tell base that a call was already undone on the app's own page (today base's button would then answer `receipt.nothing_to_undo`). Not blocking: Belege's own button covers every mode.

So the slice has two parts. **Part 1 (now):** migration, the two write tools, the undo, the page, the tests. **Part 2 (waits for base request 1):** `receipts_list` and its tests. Part 1 alone is safe on `dev`: the write tools ask first and need an id and a version. It is not released to `main` as "the AI can work with receipts" before part 2.

## 6. Files

Created: `src/Receipts/Migrations/NNN_ai_changes.sql` (NNN = the next free number when it is built, decision 18); `src/Receipts/Service/Receipts/ReceiptLinesChange.cs`, `ReceiptConfirm.cs`, `ReceiptAiUndo.cs`, (part 2) `ReceiptsList.cs`; `src/Receipts/Logic/Receipts/AiLines.cs`, `AiUndoStore.cs`; `src/Receipts/Data/Receipts/AiToolRecords.cs`, `AiSnapshot.cs`; `tests/Receipts.Tests/AiToolsTests.cs`, `AiLinesTests.cs`.
Changed: `src/Receipts/Service/Receipts/SaveReceipt.cs`, `ConfirmReceipt.cs`, `ReadReceipt.cs`; `src/Receipts/Logic/Receipts/ReceiptStore.cs`; `src/Receipts/Data/Receipts/ReceiptInput.cs`, `ReceiptRows.cs`; `src/Receipts/Pages/Receipts/ReceiptPage.cs`; `src/Receipts/Texts/de.txt`, `en.txt`, `tools.en.txt`; `tests/Receipts.Tests/AppKit.cs` (a helper `ToolCallAsync(token, tool, args)` for the tool door, and one that frees a tool for a person through `/settings/ai-tools`); `scripts/walkthrough-seed.sql` (one receipt with an open AI change, made-up data); `docs/ARCHITECTURE.md` (sections 2, 4, 6a, 9), `docs/DECISIONS.md` (one sentence: own receipts only; undo only while the version stands), `docs/STATE.md`.
No new package (C-13). No file in `base/`.

## 7. Tests

Run through the check script (C-25), heavy runs through `devq` (M-02). Every tool test goes through the real tool door with an access token.
Security (`AiToolsTests`):
1. B's receipt id through `receipt_lines_change`, `receipt_confirm`, `receipt_ai_undo`: "not found", B's rows unchanged, no `receipt_ai_changes` row. The same for a receipt B shared with A with the right to write.
2. Switch off (nothing freed, a plain token): both write tools answer `approval_needed`, the receipt and its version are unchanged. A read-only token: `read_only`.
3. The write tools called without the tool door (the service runner as a page would): `tool.only`.
4. Undo restores exactly: snapshot the receipt row and all line rows (every column), run `receipt_lines_change`, run the undo, compare: all equal except `version` (two higher) and `updated_at`. The same for `receipt_confirm` (state, `confirmed_by`, `confirmed_at`, `fingerprint`, `reasons` back).
5. Undo after the person saved the receipt: `receipt.changed_since`, nothing written. Undo twice: the second is `receipt.nothing_to_undo`. Two AI changes in a row are undone one after the other, back to the first state.
6. `receipt_confirm` is refused where `ConfirmReceipt` is refused (missing total, open difference); it sets `confirmed_by = 'ai'`.
7. A changed line is `origin = 'ai'`, an untouched one keeps `parser` or `person` and its `item_id`; a later save by the person makes all lines `person` and the notice goes away.
8. A money change by the AI on a confirmed receipt sets it back to `to_check` (as `SaveReceipt`); the existing `SaveReceipt` and `ConfirmReceipt` tests stay green after the code moved.
9. Part 2: `receipts_list` never shows B's or a shared receipt, never `reading`/`failed`, refuses more than 366 days, is refused while base's read switch is off.
Pure logic (`AiLinesTests`): `AiLines.Origins` (equal line keeps its origin, each old line used once, a changed amount is `ai`, an empty list); `AiSnapshot` JSON round trip keeps every digit and null.
Page (`ReceiptPagesTests`): the notice and the button show only for the owner and only while the version stands; the post `act=ai_undo` undoes; `PageBudgetTests` still holds (no extra trip).

## 8. Done, and how the chief checks it

- `dotnet build` without warnings, all tests green through the check script, `check-app.sh` reports no service without a mark and at most 15 main tools.
- The app starts (the start itself checks the undo contract and `tools.en.txt`).
- The chief runs it with the walkthrough seed and looks (C-10): the receipt with an AI change at 375 px and wide, light and dark, German: the notice, "Rückgängig", then the old lines are back; `/settings/ai-tools` lists `receipt_lines_change` and `receipt_confirm` with "names an undo"; `/settings/ai-activity` shows the call with before and after.
- The chief reads the diff for rule 1 of section 1 in every tool (`user_id = caller`), then runs `review-light`.
- Docs changed in the same commits (C-11); nothing private in the diff (C-06); the three base requests sent in ONE message to the base chief chat (C-26); `cleanup` at the end (C-21).
- Part 2 is opened as its own small build once base ships the read switch (look the base version up live, C-17).

## Change (chief, 2026-12-13, later): base has the switch

Base v2.0.1-dev.3 already gates every tools/call through a token or the hub, read tools included, with the person's switch "The AI may use my tools". Belege sets `BaseAppOptions.AiToolsOffByDefault = true`; `receipts_list` is then refused with `tools_off` until the person switches it on under Settings › AI tools. `ServiceInfo.Transient` exists since dev.2. So part 2 is **not** blocked: both parts are built together once Belege is synced to base dev.3 or later. Only need (3), undo in every mode, waits for base (the second base chief); Belege's own undo button covers every mode until then.
