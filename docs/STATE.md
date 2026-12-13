# receipts (Belege): state

**Working on the dev VM since 2026-12-13 evening.** Base **2.0.1-dev.6**. Locally only the build and the tests of what changed, through devq; the full tests run on GitHub before a merge into `dev` (a pull request into `dev` starts the workflow `build`; the repository is public, the owner's decision of 2026-12-13). A missing base part is built in base on its own branch (core rule C-14). Paths in docs are written as `~/projects/...`.

## Done

- Scope, decisions 1 to 17, inventory, research, architecture draft 2, pages chosen (Belege A, Beleg A): [SCOPE.md](SCOPE.md), [DECISIONS.md](DECISIONS.md), [ARCHITECTURE.md](ARCHITECTURE.md), [PAGES.md](PAGES.md).
- **Milestone 1a** (receipts by hand, edit, sums box, accept a difference, confirm, delete; B never sees A's) and the **pure part of milestone 2** (`Logic/Reading/`: number parser, `ReceiptParser`, `SureChecks`, one confirm routine, 31 made-up receipts in `tests/Receipts.Tests/Corpus/`), **merged into `dev`** on 2026-12-13 (PR 2; 102 tests green on GitHub; pages looked at in the browser at 1440 px light and 375 px dark), with the backend fixes B1, B3, B4 (filter, no chip), B6, B7, B10, B11, B12b, B13, B14.
- Milestone 0's own probe is dropped: base built `Base.Ocr` (PdfPig + RapidOcrNet), with an idle release of its memory.

## Branches

- `dev`: milestone 1a and the pure reading logic.
- `m1bc` (pushed, 3 commits): photos and files, capture page, originals on Beleg, delete with files. `dev` merged in, PdfPages from base (build result: see 1b section). Teilen and the share target not built (base parts).
- `fix-reading` (pushed): WIP commit 4f8a045 with R1-R4, R7, R12 of the fix list, not compiled; R5-R18 not done. Brief: [reviews/2026-12-13-FIXES.md](reviews/2026-12-13-FIXES.md) "Reading".
- Reviews of 13 Dec and the fix list: [reviews/](reviews/). Plans written: [plans/ai-tools.md](plans/ai-tools.md), [plans/m3-learning.md](plans/m3-learning.md), [plans/search.md](plans/search.md).
- Order: fix-reading (on top of `dev`); m1bc (PdfPages from base, merge `dev` in); page fixes P1 to P22 after m1bc; then AI tools, milestone 3. Open for the owner: a "Bestätigt" chip on the list (B4), the chip count (P11).

## Slice 1b (branch m1bc, from m1a): photos and files

- Photos and files: "Foto"/"Datei" on the list post to `/new/upload` (an empty receipt in state `reading`), `/capture/{id}` uses base's `FileDrop` and upload door (owner key `receipt:<id>`); `ReceiptFiles` (an `IFileObserver`) makes the stored file a source; "Fertig" (`FinishCapture`) judges every source by its bytes (`SourceRules`: kind, HEIC, 40 megapixels, 10 PDF pages, 60 s). `ReceiptFileAccess` lets a person who may see the receipt read its files.
- **Not built, by the owner's rule (no stopgaps): the share target** (base builds it) **and Teilen** (the dialog, `ShareReceipt`, "von <Name>" in the list). Teilen needs two base parts: a read of the household's people (name and id of the other active people) for a member, since `ListPeople` is the administrator's, and the sharer's name for a shared receipt. A shared receipt that exists (a `receipt_shares` row) is already read-only for the other person, with its originals readable through `ReceiptFileAccess`; the tests make the row by SQL.
- The reading queue is milestone 2: `FinishCapture` has the marked line `// M2: enqueue the first reading job here`. A receipt in `reading` is also one whose capture is still open.
- A PDF's pages are counted by base's `Base.Ocr.PdfPages.Count` (project reference to `base/src/Base.Ocr`, base 2.0.1-dev.7 plus sync-ocr-module from `--head`; sync again from tag v2.0.1-dev.9). The own counter is deleted. `dev` is merged into `m1bc`. Build and tests of this state: see the PR or the last commit message (WIP when not green).


## Waiting for base (asked 2026-12-13)

`Base.Ocr` (dev.3; idle release and `PdfPages.Count` in dev.4), a job queue and the web share target (second base chief), groups and a directory of the own group for sharing (after dev.4, decision 20). `FileSaver.SaveAsync` exists since dev.2. Then: migration 002, the worker and the rungs as [plans/m2-reading.md](plans/m2-reading.md) says. Later: the capability store (request 4) for Finanzen (milestone 6).

## Ready for release

Nothing yet. 0.1 (decision 16) needs reading in the worker, photos and files, and sharing, with no stopgap in the app.

## Not on GitHub

- The owner's Paperless token file `~/.config/receipts-probe/paperless.env` (keys PAPERLESS_URL, PAPERLESS_TOKEN, PAPERLESS_IP): it is on the dev VM too (mode 600); never read or print it.
- `probe/` (git-ignored milestone-0 probe, dropped) and the empty folder `~/.local/share/receipts-probe/`: not needed.
- Nothing else: no keys, no test data, no deploy.

## Notes

- After 1b/1c: plan the AI tools (decision 17, read and change, review-light), learning (3), Paperless (4).
