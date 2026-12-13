# Milestone 3: learning (plan, 2026-12-13)

Branch `m3` from `dev` (after `m1a` is merged). Spec: [../ARCHITECTURE.md](../ARCHITECTURE.md) section 4, the `003_learning.sql` block of section 2, section 3 step 5; [../DECISIONS.md](../DECISIONS.md) items 8 and 10. Rules: `CLAUDE.md`; DATA-01, DATA-02, DATA-03, SVC-01, SEC-03, CODE-04, TEST-01 (look them up by number in `base/RULES.md`).

**Scope:** pure logic, migration 003, the confirm hook, and the services the page "Gelernt" will call. **Not built:** the page "Gelernt" (**needs a picture** from the owner first), the reading worker (waits for base's job queue), no stopgap, no copy of a base part, no new package, no new page layout. Learning reaches a reading only through the parser's inputs.

## 1. Migration `src/Receipts/Migrations/003_learning.sql`
The three tables exactly as in ARCHITECTURE section 2 (`line_fixes`, `token_fixes`, `shop_profiles`), plus these additions, each with its reason as a comment in the script:

- `line_fixes`: `check (kind in ('item','discount','deposit','deposit_return'))` (the kinds of `receipt_lines`, R13) and `foreign key (item_id, user_id) references items (id, user_id) on delete set null (item_id)` (DATA-03: a fix can only point to the person's own item; PostgreSQL 18).
- `token_fixes`: `last_at timestamptz not null` (the page sorts by it, like `line_fixes`). `create index shop_signs_source on shop_signs (source_receipt) where source_receipt is not null` (signs go with their receipt).
- `alter table receipts add column layout jsonb` : the frame of the receipt as the parser saw it (section 3 below). Reason: a profile is rebuilt from the last 20 receipts, but the raw reading (`read_runs`, migration 002) is cleared after 90 days and 002 is not there yet. The column holds no item text and no amount.
- `alter table receipts add column shop_origin text check (shop_origin in ('parser','ai','person'))`: who set the shop as it stands, as `receipt_lines.origin` does for a line. Reason: signs may only be learned when a person picked the shop (R11); without it an AI's shop that a person confirms unchanged would teach.

Number 003 is used although 002 is not in the repository: base's `Migrator` orders by name and does not need a gapless row. The builder checks this in `base/src/Base.Data/Migrator.cs` before the first run; if a gap is refused, stop and tell the chief. Update the 003 block in ARCHITECTURE section 2 in the same commit (C-11).

## 2. Records (`src/Receipts/Logic/Reading/Learned.cs`, namespace `Receipts.Reading`, all public, pure)
```csharp
public sealed record LineFix(Guid ShopId, string RawNorm, string Name, string Kind, Guid? ItemId);
public sealed record TokenFix(Guid ShopId, string Wrong, string Right, int Seen);
public sealed record ShopProfile(Guid ShopId, string[] TotalWords, bool? QuantityBefore, bool? TaxLetterAfterPrice, string[] DiscountWords, string[] DepositWords, string[] ReturnWords)
{ public const int Version = 1; }   // frame words in Norm form: letters only, 3 to 20 long, never a digit
public sealed record LayoutSample(string? HeaderName, string? VatId, Guid? ParserShop, string? TotalWord, bool? QuantityBefore, bool? TaxLetterAfterPrice, string[] DiscountWords, string[] DepositWords, string[] ReturnWords);   // one receipt's layout; HeaderName and VatId are for signs only, never in a profile
public sealed record Learned(IReadOnlyList<ShopSign> Signs, IReadOnlyList<LineFix> LineFixes, IReadOnlyList<TokenFix> TokenFixes, IReadOnlyList<ShopProfile> Profiles)
{ public static readonly Learned None = new([], [], [], []); }   // all the parser takes for one person: built-in and own signs, own fixes, profiles of chains and own shops
public sealed record TaughtLine(string? Raw, string Name, string Kind, Guid? ItemId, string Origin);   // a stored line as learning reads it
```
`LayoutSample` and `ShopProfile` are stored as JSON with `System.Text.Json` (camelCase, no extra options). `ParsedReceipt` gets a last parameter `LayoutSample? Layout = null`; `ParsedLine` gets `Guid? ItemId = null, string? Raw = null` (Raw: the text of the source line that carries the name; the worker will store it in `receipt_lines.raw`).

## 3. The parser (`ReceiptParser.cs`, step 5 and the profile's words)
- New entry `public static ParsedReceipt Parse(IReadOnlyList<ReadLine> input, Learned learned)`. The old `Parse(input, signs)` stays and calls it with `Learned.None with { Signs = signs }`; every corpus test of today must pass unchanged.
- `public static string NameOf(string rawLine)`: the name part of a price line (the `name` group of `PriceTail` after the EUR removal; the whole trimmed line when it is no price line). `public static string FixKey(string rawLine) => Norm(NameOf(rawLine))`: the key of a line fix, without price and tax letter, so a fix survives a price change.
- **Two passes.** Pass 1 is today's code and finds the shop. When the shop is known and `learned` has token fixes (`Seen >= 2`) or a profile for it, the lines are classified again:
  - **Token fixes:** before `Classify`, in every line, a whole word (split on spaces) that equals `Wrong` (ordinal) becomes `Right`. Only words without a digit are touched, so a token fix can never change money. Two `Right` for one `Wrong`: the higher `Seen` wins; a tie applies none.
  - **Profile:** a price line whose `Norm(name)` starts with one of `TotalWords` is the total (beside the built-in words); `DiscountWords`, `DepositWords`, `ReturnWords` extend the kind choice in `ToLine` (first word of the name in Norm form); `QuantityBefore` decides in `JoinQuantities` which neighbour is tried first (true: the price line after the quantity line; false: the one before; null: today's order).
  - **Line fixes:** in `ToLine`, when `FixKey(c.Text)` equals a fix's `RawNorm` for this shop, the line takes the fix's `Name`, `Kind` and `ItemId`; the sign of the amount follows the kind as today.
- `Layout` is always filled: `HeaderName` = the first header line with a letter, `VatId` = the first `VatId()` match in the header in Norm form, `ParserShop` = the shop found, `TotalWord` = first word of the total line's name in Norm form, `QuantityBefore` = true or false when every joined quantity line of the receipt stood on the same side (else null), `TaxLetterAfterPrice` = true when at least one price line has a tax letter after the price and none lacks it. The three word lists stay empty in the parser (section 4 fills them). `SureChecks` is not changed. The caller sets `CheckContext.ShopHasProfile` = `learned.Profiles.Any(p => p.ShopId == parsed.ShopId)`.

## 4. Learning, pure (`src/Receipts/Logic/Reading/Learning.cs`, `public static class Learning`)
```csharp
public const int MinReceipts = 3, LastReceipts = 20, MaxTokenEdits = 2, TokenFromSeen = 2; public const double Agreement = 0.90;
/// Name and VAT sign of a receipt whose shop a person picked. Empty unless kind is "receipt" and shopOrigin is "person". Never an address or phone: only HeaderName and VatId.
public static IReadOnlyList<ShopSign> SignsOf(LayoutSample layout, Guid shopId, string receiptKind, string? shopOrigin);
/// One fix per line with Origin "person" and a Raw, when Name differs from NameOf(Raw) or the kind differs from the kind the parser gives that raw line. Lines "ai" and "parser" give none.
public static IReadOnlyList<LineFix> LineFixesOf(Guid shopId, IReadOnlyList<TaughtLine> lines);
/// Word pairs (wrong, right) from the same lines: NameOf(Raw) and Name have the same number of words; a pair counts when the two words differ, both have at least 4 letters and no digit, and their edit distance is 1 or 2. Each pair once per receipt.
public static IReadOnlyList<(string Wrong, string Right)> TokenPairsOf(IReadOnlyList<TaughtLine> lines);
/// Adds to a sample the first word (Norm, letters only, 3 to 20) of each line of kind discount, deposit, deposit_return whose Origin is "person" or "parser". Nothing else of a line enters.
public static LayoutSample WithFrameWords(LayoutSample layout, IReadOnlyList<TaughtLine> lines);
/// Null with fewer than MinReceipts samples or when no feature enters. A feature (a value of a bool, or one word) enters when at least 3 samples show it and it is in at least 90 % of the samples that show that feature at all.
public static ShopProfile? Rebuild(Guid shopId, IReadOnlyList<LayoutSample> samples);
```
The edit distance is a small private Levenshtein in this file. `Rebuild` never reads `HeaderName`, `VatId` or `ParserShop`.

## 5. Learning in the database (`src/Receipts/Logic/Receipts/LearningStore.cs`, `internal static class LearningStore`, takes a transaction, SVC-01)
```csharp
public static ValueTask LearnAsync(SqlTx tx, Guid receipt, Guid owner, DateTimeOffset now, CancellationToken ct);   // once, from ConfirmAsync, only for by == "person"; every statement names the owner (DATA-03)
public static ValueTask<Learned> ForParserAsync(SqlTx tx, Guid person, CancellationToken ct);   // the parser's inputs for this person (the worker later, the tests now)
public static ValueTask RebuildProfileAsync(SqlTx tx, Guid shopId, DateTimeOffset now, CancellationToken ct);
```
`LearnAsync`, in this order:
1. Read the receipt (`kind, shop_id, shop_text, shop_origin, reader, layout`) with `id = $1 and user_id = $2`.
2. **The shop.** When `shop_id` is null, `shop_text` is not empty and `shop_origin = 'person'`: find a shop whose `Norm(name)` equals `Norm(shop_text)` among the built-in chains (`user_id is null`) and the owner's own shops (compare in C#); none: insert an own shop (`user_id = owner`). Set `receipts.shop_id`. No shop: stop here.
3. **Signs** from `Learning.SignsOf`: `insert into shop_signs (..., user_id, source_receipt) ... on conflict do nothing` with `user_id = owner`. A sign whose value a built-in sign already has is skipped.
4. **Lines** (`raw, name, kind, item_id, origin` with `receipt_id` and `user_id`): `LineFixesOf` → upsert `line_fixes` (`on conflict (user_id, shop_id, raw_norm) do update set name, kind, item_id, seen = seen + 1, last_at`); `TokenPairsOf` → upsert `token_fixes` (`seen = seen + 1`).
5. **Profile**, only when `reader in ('text','ocr')` and `layout` is not null: store `WithFrameWords(layout, lines)` back into `receipts.layout`, then `RebuildProfileAsync(shop)`.

`RebuildProfileAsync`: one statement reads **only the column `layout`** of the last 20 receipts with `shop_id = $1, confirmed_by = 'person', reader in ('text','ocr'), layout is not null`, newest `confirmed_at` first. For an own shop it adds `r.user_id = s.user_id`; for a built-in chain it reads every person's receipts: **the one DATA-03 exception**, with a comment that names ARCHITECTURE section 4 and decision 10. Result null: delete the row; else upsert `shop_profiles` (`version = ShopProfile.Version`, `from_receipts` = number of samples).

`ForParserAsync`: signs `where user_id is null or user_id = $1`; `line_fixes` and `token_fixes` `where user_id = $1` (line fixes: newest 5000 by `last_at`); profiles `join shops s ... where (s.user_id is null or s.user_id = $1) and p.version = 1`.

## 6. Changes to existing code
- `Logic/Receipts/ReceiptStore.cs`, `ConfirmAsync`: after the update, `if (by == "person") await LearningStore.LearnAsync(tx, id, row.Owner, now, ct);`. `"auto"` never learns (R11). No other caller change.
- `Service/Receipts/SaveReceipt.cs`: today it deletes all lines and writes them as `person` without `raw`. New: read the old lines first (`position, raw, source_index, item_id, origin, kind, name, quantity, unit_price, amount`). A saved line whose form row is the row of an old line (`LineInput.Index` ↔ old `position`; the builder confirms the mapping in `ReceiptPage.LineRow` and `ReceiptInput.Clean`, and keeps `Index` in `CleanLine`) keeps that line's `raw`, `source_index` and `item_id`; it keeps the old `origin` when kind, name, quantity, unit price and amount are all unchanged, otherwise it is `person`. A new row is `person` without `raw`. The shop: when the typed text replaces the shop (the existing `case`), also set `shop_origin = 'person'`.
- `Service/Receipts/DeleteReceipt.cs`: also `delete from shop_signs where source_receipt = $1 and user_id = $2` (001 says a sign goes with its receipt; nothing does it yet). Fixes stay (they are counted over many receipts).
- `ReceiptsHost.cs`: a new permission `receipts.learned.reset`; no role lists it, so only the administrator has it (the builder checks in base how the admin role gets permissions, SEC-03; if admin needs it listed, list it there). `Texts/de.txt` and `en.txt`: only the error text `learned.not_found` if base asks for a text per code (I18N-02). No page texts.

## 7. Services for the later page (`src/Receipts/Service/Learned/`, namespace `Receipts.Learned`; records in `src/Receipts/Data/Learned/LearnedRows.cs`)
| Class | Op, permission | In → out | Rule |
|---|---|---|---|
| `ReadLearned` | Read, `receipts.read` | `LearnedQuery(Guid? ShopId)` → `LearnedView(Signs, LineFixes, TokenFixes, Profiles)` | own rows only (`user_id = c.UserId`); built-in signs are not listed; profiles of chains and own shops as read-only rows (`ShopName, FromReceipts, UpdatedAt`, the feature words) |
| `DeleteLearnedSign` | Write, `receipts.write` | `Guid Id` → `Unit` | `delete ... where id = $1 and user_id = $2`; no row: `Error.NotFound()` (the same answer for a foreign and a missing id) |
| `DeleteLineFix` | Write, `receipts.write` | `LineFixKey(Guid ShopId, string RawNorm)` → `Unit` | the same, with `user_id = c.UserId` |
| `DeleteTokenFix` | Write, `receipts.write` | `TokenFixKey(Guid ShopId, string Wrong, string Right)` → `Unit` | the same |
| `ResetShopProfile` | Write, `receipts.learned.reset` | `Guid ShopId` → `Unit` | only a built-in chain (`shops.user_id is null`), else `NotFound`; deletes the row; it grows again from later confirms |

Rows: `LearnedSignRow(Guid Id, Guid ShopId, string ShopName, string Kind, string ValueNorm)`, `LineFixRow(Guid ShopId, string ShopName, string RawNorm, string Name, string Kind, int Seen, DateTimeOffset LastAt)`, `TokenFixRow(Guid ShopId, string ShopName, string Wrong, string Right, int Seen, DateTimeOffset LastAt)`, `ProfileRow(Guid ShopId, string ShopName, bool Shared, int FromReceipts, DateTimeOffset UpdatedAt, ShopProfile Profile)`. Each service gets `[NoTool("...")]` with its reason, as the receipt services have. An own shop's profile is removed by deleting nothing here: it is rebuilt from the person's receipts; a reset for own shops is left to the page's picture.

## 8. Tests (`tests/Receipts.Tests/`)
New made-up corpus files (C-06: invented shop, items, numbers), one new shop "Hofladen Beispiel", VAT id `DE000000050`, a built-in total word (`SUMME`), and its own discount word `HOFBONUS`:
`50-hofladen-erster.txt` (rung text, expects `shop_unknown`), `51-hofladen-zweiter.txt`, `52-hofladen-dritter.txt`, `53-hofladen-ocr.txt` (rung ocr, conf 0.95). All four hold the misread word `TOMATFN` and the line `HOFBONUS  -0,50`. The headers of 51 to 53 give the reasons **without** learning, so `ReceiptParserCorpusTests` stays green.

`LearningTests.cs` (pure):
- **The milestone's sentence:** parse 50 → `shop_unknown`; `SignsOf` its layout with a new shop id and `shop_origin = person`; parse 51 with those signs → no reasons, `MayAutoConfirm` true for rung text. A sign is not learned from kind `invoice` or `order`, nor with `shop_origin` `parser`, `ai` or null; a sign is only the header name and the VAT id.
- Line fix: a person line with raw `TOMATFN 1,99 B` and name `Tomaten` gives a fix; parsing 51 with it names the line `Tomaten`; the fix still applies at another price; a line of origin `ai` or `parser` gives no fix and no token pair (R11).
- Token fix: the pair (`TOMATFN`, `TOMATEN`) with `Seen = 1` changes nothing, with `Seen = 2` it applies; a word with a digit is never changed; a tie applies none; distance 3 gives no pair.
- Profile: 2 samples → null; 3 agreeing → the feature enters; 10 samples with 8 agreeing (80 %) → it does not, with 9 (90 %) it does; `HOFBONUS` enters `DiscountWords` after three receipts and then 53 (ocr) is read sure with `ShopHasProfile` true and is not sure without the profile.
- **The profile holds no line text and no amount:** build it from 50 to 53; its JSON contains no item name of those receipts, no header name, no VAT id, and no digit.

`LearningStoreTests.cs` (database, with `AppKit` and two persons A and B as `ReceiptPagesTests` does; a private helper inserts a read receipt by SQL as the worker will: `to_check`, `reader`, `layout`, lines with `raw` and `origin`):
- **Nothing crosses persons:** A confirms a corrected receipt of an own shop and of a built-in chain. `ForParserAsync(B)` has none of A's signs, line fixes, token fixes or A's own-shop profile; `ReadLearned` as B lists none; B's `DeleteLearnedSign`, `DeleteLineFix`, `DeleteTokenFix` on A's rows answer not found and delete nothing. The other direction too. With a receipt of A shared to B with write: B's confirm teaches A (the owner), never B.
- **The chain profile is the only shared thing:** after three person confirms by A and B together on a built-in chain, `ForParserAsync` of a third person C has the profile; the stored `profile` JSON has no item name, no header name and no digit.
- **R11:** a receipt confirmed through `ConfirmAsync(..., "auto", ...)` leaves `shop_signs`, `line_fixes`, `token_fixes`, `shop_profiles` unchanged; a person confirm of a receipt whose lines are all `ai` writes no fix; an `ai_text` receipt does not enter a profile.
- Save keeps `raw` and `origin` of an untouched line and sets `person` on a changed one; deleting a receipt removes the signs learned from it. `ResetShopProfile`: refused for a member (permission), works for the administrator, `NotFound` for an own shop. If an architecture test for tables with `user_id` exists (grep `user_id` in `tests/`), `line_fixes` and `token_fixes` satisfy it or are named there with the reason (they hang on the person and the shop, not on a receipt).

## 9. Files
Created: `Migrations/003_learning.sql`; `Logic/Reading/Learned.cs`, `Logic/Reading/Learning.cs`; `Logic/Receipts/LearningStore.cs`; `Data/Learned/LearnedRows.cs`; `Service/Learned/{ReadLearned,DeleteLearnedSign,DeleteLineFix,DeleteTokenFix,ResetShopProfile}.cs` (all under `src/Receipts/`); `tests/Receipts.Tests/{LearningTests,LearningStoreTests}.cs`; `tests/Receipts.Tests/Corpus/50..53-*.txt`.
Changed: `Logic/Reading/ReceiptParser.cs`, `Logic/Receipts/ReceiptStore.cs`, `Service/Receipts/{SaveReceipt,DeleteReceipt}.cs`, `Data/Receipts/ReceiptInput.cs` (`CleanLine.Index`), `ReceiptsHost.cs`, `Texts/*.txt` if needed, `docs/ARCHITECTURE.md` (003 block, section 4: the two columns, the fix key, the digit rule), `docs/DECISIONS.md` (one sentence each: `receipts.layout`, `shop_origin`, token fixes never touch a word with a digit), `docs/STATE.md`.

## 10. Done, and how the chief checks it
- **Order of work** (small commits, C-09): 1. Records, `NameOf`, `FixKey`, `Layout` in the parser; corpus still green. 2. Step 5 and the profile's words in the parser, with the pure tests. 3. `Learning` with its tests and the four corpus files. 4. Migration 003, `LearningStore`, the hook, `SaveReceipt`, `DeleteReceipt`. 5. The services and the database tests. 6. Docs.
- `base/tools/check.sh --quick` through `devq nice -n 10` is green for the builder; the chief runs the full check once before the merge into `dev`.
- The chief reads the diff for: every statement in `LearningStore` and `Service/Learned/` names `user_id` except the one marked chain statement; `LearnAsync` is called in exactly one place and only for `"person"`; no file under `Pages/` or `Components/` changed (`git diff --stat dev -- src/Receipts/Pages src/Receipts/Components` is empty); no package added (`Directory.Packages.props` unchanged); `base/` unchanged.
- The chief runs the three tests by name and sees them pass: the milestone's sentence, "nothing crosses persons", and "the profile holds no line text and no amount".
- Existing pages look as before (no look change, so no new pictures); a hand-made receipt still saves, confirms and deletes on a running app. Open after this milestone: the page "Gelernt" (**needs a picture**), and the worker's call of `ForParserAsync` and its writing of `layout`, `raw` and `shop_origin = 'parser'` (with milestone 2's worker).
