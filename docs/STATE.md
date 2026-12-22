# receipts (Belege): state

**Working on the dev VM since 2026-12-13 evening.** Base **2.0.1-dev.24** on `dev`. Locally only the build and the tests of what changed, through devq; the full tests run on GitHub before a merge into `dev` (a pull request into `dev` starts the workflow `build`; the repository is public, the owner's decision of 2026-12-13). A missing base part is built in base on its own branch (core rule C-14). Paths in docs are written as `~/projects/...`.

## Done

- Scope, decisions 1 to 17, inventory, research, architecture draft 2, pages chosen (Belege A, Beleg A): [SCOPE.md](SCOPE.md), [DECISIONS.md](DECISIONS.md), [ARCHITECTURE.md](ARCHITECTURE.md), [PAGES.md](PAGES.md).
- **Milestone 1a** (receipts by hand, edit, sums box, accept a difference, confirm, delete; B never sees A's) and the **pure part of milestone 2** (`Logic/Reading/`: number parser, `ReceiptParser`, `SureChecks`, one confirm routine, 31 made-up receipts in `tests/Receipts.Tests/Corpus/`), **merged into `dev`** on 2026-12-13 (PR 2; 102 tests green on GitHub; pages looked at in the browser at 1440 px light and 375 px dark), with the backend fixes B1, B3, B4 (filter, no chip), B6, B7, B10, B11, B12b, B13, B14.
- **Reading fixes R1 to R18** of the 13 Dec review (PR 4, merged 2026-12-13 23:36; 147 tests green on GitHub): the reader can no longer confirm a wrong receipt by itself; decisions 22 (the day rule) and 23 (discount words).
- **Slice 1b, photos and files** (PR 3, merged 2026-12-15; GitHub green; looked at: photo upload, Fertig, the original on Beleg at 375 px light and 1440 px dark): capture page, originals on Beleg, delete with files, base's `PdfPages.Count`. Teilen and the share target not built (base parts).
- **Page fixes P1, P2/P7, P5, P13, P16, P17, P19 to P23** (PR 5, merged 2026-12-15; GitHub green; looked at: Foto as the main action on phone and wide, a read-only shared receipt without form); P10 was already right; decisions 24 to 27.
- Base `sync-base.sh` now copies `Base.Ocr` (built by Belege in base, merged and tagged `v2.0.1-dev.9`).
- Milestone 0's own probe is dropped: base built `Base.Ocr` (PdfPig + RapidOcrNet), with an idle release of its memory.

- **Reading (branch `reading`, 22 Dec, not merged):** migration 002 (`read_runs`), job `receipt.read` on base's queue with base's `IOcr`, queued by "Fertig", auto-confirm of a sure digital PDF, `to_check` with reasons or `failed` with a code, one notification for the owner. Details: [plans/m2-reading.md](plans/m2-reading.md) "Change 22 Dec". Not looked at in the running app yet; no OCR engine ran in the tests (a fake `IOcr`).

## Branches

- `dev`: everything above; no open branch or PR of Belege's own.
- Reviews of 13 Dec and the fix list: [reviews/](reviews/). Plans written: [plans/ai-tools.md](plans/ai-tools.md), [plans/m3-learning.md](plans/m3-learning.md), [plans/search.md](plans/search.md).
- **Next step:** `receipts_list` (ARCHITECTURE 6a, the AI's read tool, off until the person turns it on), then the AI tools plan ([plans/ai-tools.md](plans/ai-tools.md)) and milestone 3. Reading in a job is on branch `reading` (waiting for the check on GitHub and a look in the running app). Open for the owner: a "Bestätigt" chip on the list (B4), the chip count (P11); the later page items P3, P4, P6, P8, P11, P12, P14.

## Waiting for base (asked 2026-12-13)

`Base.Ocr` (dev.3; idle release and `PdfPages.Count` in dev.4), a job queue and the web share target (second base chief), groups and a directory of the own group for sharing (after dev.4, decision 20). `FileSaver.SaveAsync` exists since dev.2. Migration 002 and the reading job are built (branch `reading`). Later: the capability store (request 4) for Finanzen (milestone 6).

## Ready for release

Nothing yet. 0.1 (decision 16) needs reading in the worker, photos and files, and sharing, with no stopgap in the app.

## Not on GitHub

- The owner's Paperless token file `~/.config/receipts-probe/paperless.env` (keys PAPERLESS_URL, PAPERLESS_TOKEN, PAPERLESS_IP): it is on the dev VM too (mode 600); never read or print it.
- `probe/` (git-ignored milestone-0 probe, dropped) and the empty folder `~/.local/share/receipts-probe/`: not needed.
- Nothing else: no keys, no test data, no deploy.

## Notes

- After 1b/1c: plan the AI tools (decision 17, read and change, review-light), learning (3), Paperless (4).
