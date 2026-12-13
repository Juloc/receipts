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
