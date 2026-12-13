# Milestone 1b and 1c: photos, files and sharing (plan, 2026-12-13)

The last two slices of milestone 1, built together on branch `m1bc` from `dev` (after `m1a` is merged). Architecture: [../ARCHITECTURE.md](../ARCHITECTURE.md) sections 1 (untrusted bytes), 2 (`receipt_sources`, `receipt_shares`), 5 (pages, sharing into Belege); pages: [../PAGES.md](../PAGES.md) sections Belege, Beleg, Foto, Teilen (the owner's drafts in Juloc/ui-designer branch `receipts-drafts`, `designer/src/live/receipts/`).

## Done when

- A person adds a receipt by **photo** (`/capture`: several photos in order, strip with "löschen" and "nach vorn", "Fertig" makes one receipt) and by **file** (JPEG, PNG, WebP or PDF up to 10 pages) from the list's bar "Foto", "Datei". The receipt is created in state `reading` with its `receipt_sources` rows (the queue comes in milestone 2: until then the receipt stays `reading` and can be edited by hand, which moves it to `to_check`).
- The Beleg page shows the originals in the left column (phone: tab "Bon"): pictures through base's file storage, a PDF as its pages or as a link; "Noch kein Bild" only without any source.
- **Untrusted bytes** follow section 1 exactly: kinds by magic bytes, HEIC refused with "Bitte als JPEG aufnehmen", over 40 megapixels refused from the header, PDF over 10 pages refused, a 60 s cancel, the person's quota. Tested.
- **Sharing into Belege** from another phone app: a `share_target` in the manifest plus its route, as a marked stopgap (`// STOPGAP(base): share target, base request 5`) unless base 2.0.0 already has one (look in `base/` first and use it).
- **Teilen** dialog (PAGES.md "Teilen"): the owner shares a receipt with a person of the household and takes it back; the other person sees it in the list ("von <Name>") and on its page read-only (or with the rights PAGES.md names). Only the owner shares, deletes, and sees the booking row.
- Delete removes the receipt's files too.
- Tests (security and pure logic only): magic-byte kinds and HEIC refusal; page and megapixel limits; B cannot see, open, read a source of, change, share or delete A's receipt until shared; after sharing B sees exactly what PAGES.md allows; after unsharing B gets 404 again; files of a deleted receipt are gone.
- `base/tools/check.sh` (through `devq nice -n 10`) green; walkthrough list and page budget seed name `/capture`.

## Not in this slice

Reading and the queue (milestone 2), booking links (6), AI. No new package (SkiaSharp comes with milestone 2). No change to `base/`. Nothing on a page beyond what PAGES.md and the drafts show; a missing base part is named in the report, built as a marked stopgap.

## Exact shapes (chief, 2026-12-13)

Base 2.0.0 has: the upload door `POST /files/upload` (drawn by `FileDrop(action, name)`; fields `owner` = an owner key such as `receipt:<id>`, `return` = a local path), the download door `GET /files/{id}`, `IFileAccess` (who besides the owner may read a file), `IFileObserver` (told after a file is stored), `FileKinds.Sniff` (magic bytes). It has **no** job queue and **no** share target. Use these; do not write an upload of your own.

**The flow of a photo or file receipt:**
1. "Foto" or "Datei" on the list posts to `POST /new/upload` (service `StartUpload`): creates an empty receipt of the caller in state `reading`, kind `receipt`, no lines; redirects to `/capture/{id}`.
2. `/capture/{id}` (`Pages/Receipts/CapturePage.cs`): phone: a file field with `accept="image/jpeg,image/png,image/webp,application/pdf" capture="environment"` inside base's `FileDrop` posting to `/files/upload` with `owner=receipt:{id}` and `return=/capture/{id}`; wide: the `FileDrop` alone. Below, the strip of this receipt's sources in order ("Foto 1 von 3"), each with "löschen" and "nach vorn" (forms to `/capture/{id}/remove` and `/capture/{id}/up`). "Fertig" posts to `/capture/{id}/done`.
3. `Logic/Receipts/ReceiptFiles.cs : IFileObserver`: in `SavedAsync`, when the owner key is `receipt:<guid>` and that receipt belongs to the file's user and is in state `reading`, insert a `receipt_sources` row (next `position`, `sha256` from the stored file, `page` null). Anything else: do nothing. It never throws (log the code only, R21).
4. `Service/Receipts/FinishCapture.cs` (`/capture/{id}/done`): checks every source with `Logic/Receipts/SourceRules.cs` (pure: `static string? Refuse(ReadOnlySpan<byte> head, long size, int? pdfPages, (int W, int H)? imageSize)` returning a code or null): kinds jpeg, png, webp, pdf only by `FileKinds.Sniff`; HEIC (`ftypheic`, `ftypheix`, `ftypmif1` in the head) → `receipts.heic` ("Bitte als JPEG aufnehmen"); width × height over 40 000 000 from the image header (JPEG SOF, PNG IHDR, WebP VP8/VP8L/VP8X; write the small header readers yourself, no package) → `receipts.too_large`; a PDF over 10 pages (count `/Type /Page` objects in the first 2 MB is not reliable: count `/Type\s*/Page[^s]` over the whole file with a 60 s cancel) → `receipts.too_many_pages`. A refused source is removed and named; none left → `receipts.no_source`. Otherwise the receipt stays `reading` and the page goes to `/r/{id}`. **Milestone 2 adds the queue: leave one marked line `// M2: enqueue the first reading job here` where it belongs.** A duplicate `sha256` (unique index `receipt_sources_dup`) → `receipts.same_file` with a link to the other receipt.
5. `IFileAccess` in `Logic/Receipts/ReceiptFileAccess.cs`: a file whose `receipt_sources` row belongs to a receipt in `visible_receipts(caller)` may be read; nothing else.
6. Delete: `DeleteReceipt` also deletes the receipt's files through base's file service (the bin), in the same transaction where base allows it, else right after.
7. Share target: `Pages/Receipts/ShareTargetPage.cs` at `POST /share` (manifest `share_target` with `method POST`, `enctype multipart/form-data`, `files` accepting images and PDF) — a **stopgap** `// STOPGAP(base): share target, base request 5`: it creates the receipt like step 1 and stores the shared files through base's file part (find the base method that stores a file for a person on the server; if base has none, stop and report: do not write files to disk yourself).
8. Teilen: `Service/Receipts/ShareReceipt.cs` (owner only: set or remove one `receipt_shares` row; the person must be in the owner's household as base's people service gives it), a `DialogCard` on Beleg from "⋯ → Teilen" listing household persons with a switch each and "darf ändern" (`can_write`). The list row shows "von <Name>" for a shared receipt; the page is read-only unless `can_write`; only the owner sees Teilen, Löschen and the booking row.

**Texts:** every new text in `Texts/de.txt` and `en.txt`. **Tests** (in `tests/Receipts.Tests/`): `SourceRulesTests` (each code, a JPEG/PNG/WebP header under and over the limit, a HEIC head, a PDF of 10 and 11 pages); `ReceiptAccessTests` extended: B cannot open `/capture/{id}`, finish, remove a source, download a source file, share or delete A's receipt; after a share B sees it read-only (or can edit with `can_write`); after unsharing 404 again; the files of a deleted receipt are in the bin.

**How the chief checks:** the check green; the pages `/capture/{id}` and `/r/{id}` with photos at 375 and 1440 px, light and dark; a real JPEG from the phone and a PDF through the page.

## Change (owner, 2026-12-13): no stopgaps

The owner forbids stopgaps and copies of base parts. Every "stopgap" above is dropped: the share target, the job queue and the OCR come only from base (asked for: base requests 5, 6, 7 and `Base.Ocr`) and are wired after base tags them. Until then this slice builds only what needs no missing base part.
