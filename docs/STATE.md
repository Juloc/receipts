# receipts (Belege): state

**Working on the dev VM since 2026-12-13 evening.** Base **2.0.1-dev.75** on `dev`. Locally only the build and the tests of what changed, through devq; the full tests run on GitHub before a merge into `dev` (a pull request into `dev` starts the workflow `build`; the repository is public, the owner's decision of 2026-12-13). A missing base part is built in base on its own branch (core rule C-14). Paths in docs are written as `~/projects/...`.

## Done

- Scope, decisions 1 to 17, inventory, research, architecture draft 2, pages chosen (Belege A, Beleg A): [SCOPE.md](SCOPE.md), [DECISIONS.md](DECISIONS.md), [ARCHITECTURE.md](ARCHITECTURE.md), [PAGES.md](PAGES.md).
- **Milestone 1a** (receipts by hand, edit, sums box, accept a difference, confirm, delete; B never sees A's) and the **pure part of milestone 2** (`Logic/Reading/`: number parser, `ReceiptParser`, `SureChecks`, one confirm routine, 31 made-up receipts in `tests/Receipts.Tests/Corpus/`), **merged into `dev`** on 2026-12-13 (PR 2; 102 tests green on GitHub; pages looked at in the browser at 1440 px light and 375 px dark), with the backend fixes B1, B3, B4 (filter, no chip), B6, B7, B10, B11, B12b, B13, B14.
- **Reading fixes R1 to R18** of the 13 Dec review (PR 4, merged 2026-12-13 23:36; 147 tests green on GitHub): the reader can no longer confirm a wrong receipt by itself; decisions 22 (the day rule) and 23 (discount words).
- **Slice 1b, photos and files** (PR 3, merged 2026-12-15; GitHub green; looked at: photo upload, Fertig, the original on Beleg at 375 px light and 1440 px dark): capture page, originals on Beleg, delete with files, base's `PdfPages.Count`. Teilen and the share target not built (base parts).
- **Page fixes P1, P2/P7, P5, P13, P16, P17, P19 to P23** (PR 5, merged 2026-12-15; GitHub green; looked at: Foto as the main action on phone and wide, a read-only shared receipt without form); P10 was already right; decisions 24 to 27.
- Base `sync-base.sh` now copies `Base.Ocr` (built by Belege in base, merged and tagged `v2.0.1-dev.9`).
- Milestone 0's own probe is dropped: base built `Base.Ocr` (PdfPig + RapidOcrNet), with an idle release of its memory.

- **Reading** (22 Dec): migration 002 (`read_runs`), job `receipt.read` on base's queue with base's `IOcr`, queued by "Fertig"; `to_check` with reasons or `failed` with a code, one notification. Looked at in the running app with a made-up PDF and made-up photos (straight and turned): shop, day, total and items right.
- **Learning** (22 Dec): migration 003; a person's confirm teaches signs, line and token fixes and the shop's profile, and the reading uses them, so a second digital receipt of a confirmed shop confirms itself. Tested with made-up receipts; not looked at in the running app. No page "Gelernt" yet (needs a picture); its services are in `Service/Learnings/`.

- **AI tools** (22 Dec; called through the real tool door in the running app: list, search, create, change, confirm, undo in the right order, refusals): read, search, create, change, confirm, accept, reread, undo, delete (bin 30 days), restore, learned things; migration 004; notice and "Rückgängig" on the receipt page; off until the person switches it on (ARCHITECTURE 6a). Tested through the tool door with an access token; the two dangerous tools' effect through the service runner (no hub in the tests). Not looked at in the running app; `review-light` still to do.

- **The new pages** (22 Dec, branch `pages`): list with reasons, receipt with `DocView` and `LineEditor`, original in the whole window, capture in one step, bin page; a delete goes to the bin with Undo; page pictures in `receipt_pages`. Not looked at with real uploads.
- **Round 2** (23 Dec, branch `pages`): the ten points of the spec's round 2 (tabs keep what is typed, no form while reading, empty captures hidden, "Von Hand" without a question, search through all months with counts, folded head, payment read, smaller fixes). Waiting for base: the photo strip and the line editor's column choice; a public icon-only-on-a-phone key for a list row (the bin's "Zurückholen" is an icon at every width).
- **Limits of base 2.0.1-dev.69:** the inline original is at most 70% of the window high (`base/src/Base.Ui/Components/DocView/DocView.css:14`); the Gallery has no actions, so the capture strip uses list rows with a small picture.

## Branches

- `dev`: everything above; no open branch.
- Reviews of 13 Dec and the fix list: [reviews/](reviews/). Plans written: [plans/ai-tools.md](plans/ai-tools.md), [plans/m3-learning.md](plans/m3-learning.md), [plans/search.md](plans/search.md).
- **Next step:** merge `pages` (review), then the settings pages "Gelernt" and "Eingänge", each with its approved draft; `review-light` for the AI tools.

## Waiting for base (asked 2026-12-13)

`Base.Ocr` (dev.3; idle release and `PdfPages.Count` in dev.4), a job queue and the web share target (second base chief), groups and a directory of the own group for sharing (after dev.4, decision 20). `FileSaver.SaveAsync` exists since dev.2. Migration 002 and the reading job are built. Later: the capability store (request 4) for Finanzen (milestone 6).

## Ready for release

Nothing yet. 0.1 (decision 16) needs reading in the worker, photos and files, and sharing, with no stopgap in the app.

## Not on GitHub

- The owner's Paperless token file `~/.config/receipts-probe/paperless.env` (keys PAPERLESS_URL, PAPERLESS_TOKEN, PAPERLESS_IP): it is on the dev VM too (mode 600); never read or print it.
- `probe/` (git-ignored milestone-0 probe, dropped) and the empty folder `~/.local/share/receipts-probe/`: not needed.
- Nothing else: no keys, no test data, no deploy.

## Notes

- After 1b/1c: plan the AI tools (decision 17, read and change, review-light), learning (3), Paperless (4).
