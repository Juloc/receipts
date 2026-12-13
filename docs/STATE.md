# receipts (Belege): state

**Working, on Debian (WSL) since 2026-12-13.** Base **2.0.0**. Builders run only `check.sh --quick` through devq; the chief runs the full check once before a merge into `dev`. **No stopgaps and no copies of base parts** (owner, 2026-12-13): a missing base part goes to the base chief, Belege waits for its tag.

## Done

- Scope, decisions 1 to 17, inventory, research, architecture draft 2, pages chosen (Belege A, Beleg A): [SCOPE.md](SCOPE.md), [DECISIONS.md](DECISIONS.md), [ARCHITECTURE.md](ARCHITECTURE.md), [PAGES.md](PAGES.md).
- **Milestone 1a** (receipts by hand, edit, sums box, accept a difference, confirm, delete; B never sees A's) and the **pure part of milestone 2** (`Logic/Reading/`: number parser, `ReceiptParser`, `SureChecks`, one confirm routine, 31 made-up receipts in `tests/Receipts.Tests/Corpus/`), together on branch `m1a`.
- Milestone 0's own probe is dropped: base built `Base.Ocr` (PdfPig + RapidOcrNet), with an idle release of its memory.

## In progress

- Full check of `m1a` (with the walkthrough), then the pictures at 375 and 1440 px, light and dark, then merge into `dev`.
- **1b/1c** on branch `m1bc` (builder): photo and file upload through base's file doors, the originals on Beleg, sharing with the household. Plan: [plans/m1bc-photos-files-sharing.md](plans/m1bc-photos-files-sharing.md).

## Waiting for base (asked 2026-12-13)

`Base.Ocr` (v2.0.1-dev.3, idle release dev.4), a job queue (request 6), the web share target and a server-side file save (requests 5 and 7). Then: migration 002, the worker and the rungs as [plans/m2-reading.md](plans/m2-reading.md) says. Later: the capability store (request 4) for Finanzen (milestone 6).

## Ready for release

Nothing yet. 0.1 (decision 16) needs reading in the worker, photos and files, and sharing, with no stopgap in the app.

## Notes

- The Paperless token is in `~/.config/receipts-probe/paperless.env` (mode 600, the owner's); `probe/` (git-ignored) is unused and can go.
- After 1b/1c: plan the AI tools (decision 17, read and change, review-light), learning (3), Paperless (4).
