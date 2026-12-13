# receipts (Belege): state

**Working, on Debian (WSL) since 2026-12-13.** Base **2.0.0**. Builders run only `check.sh --quick` through devq; the chief runs the full check once before a merge into `dev`. **No stopgaps and no copies of base parts** (owner, 2026-12-13): a missing base part goes to the base chief, Belege waits for its tag.

## Done

- Scope, decisions 1 to 17, inventory, research, architecture draft 2, pages chosen (Belege A, Beleg A): [SCOPE.md](SCOPE.md), [DECISIONS.md](DECISIONS.md), [ARCHITECTURE.md](ARCHITECTURE.md), [PAGES.md](PAGES.md).
- **Milestone 1a** (receipts by hand, edit, sums box, accept a difference, confirm, delete; B never sees A's) and the **pure part of milestone 2** (`Logic/Reading/`: number parser, `ReceiptParser`, `SureChecks`, one confirm routine, 31 made-up receipts in `tests/Receipts.Tests/Corpus/`), together on branch `m1a`.
- Milestone 0's own probe is dropped: base built `Base.Ocr` (PdfPig + RapidOcrNet), with an idle release of its memory.

## Stopped 2026-12-13 (work moves to the dev VM). Branches

- `dev`: the generated app plus this page; nothing of the milestones yet.

- `m1a` (local and pushed up to the walkthrough fix; later commits are docs only): full check NOT run yet (withdrawn from devq). Last full check before the m2 merge: build, rules, budgets, tests green; walkthrough failed on a stale `/files/.../delete` line, now removed. Next: full check, pictures at 375 and 1440 px light and dark, then merge into `dev`.
- `m1bc` (pushed, 3 commits): photos and files, capture page, originals on Beleg, delete with files. **Not compiled** after the builder's last fixes. Teilen and the share target not built (base parts). Own PDF page counter must be replaced by base's `PdfPages.Count` (dev.4) before the merge.
- `fix-reading` (pushed): WIP commit 4f8a045 with R1-R4, R7, R12 of the fix list, not compiled; R5-R18 not done. Brief: [reviews/2026-12-13-FIXES.md](reviews/2026-12-13-FIXES.md) "Reading".
- Reviews of 13 Dec and the fix list: [reviews/](reviews/). Plans written: [plans/ai-tools.md](plans/ai-tools.md), [plans/m3-learning.md](plans/m3-learning.md), [plans/search.md](plans/search.md).
- Order after midnight: finish fix-reading; full check of m1a, merge into dev; sync base dev.4 (Base.Ocr idle release, PdfPages); m1bc fix and merge; backend and page fixes; then AI tools, milestone 3.

## Waiting for base (asked 2026-12-13)

`Base.Ocr` (dev.3; idle release and `PdfPages.Count` in dev.4), a job queue and the web share target (second base chief), groups and a directory of the own group for sharing (after dev.4, decision 20). `FileSaver.SaveAsync` exists since dev.2. Then: migration 002, the worker and the rungs as [plans/m2-reading.md](plans/m2-reading.md) says. Later: the capability store (request 4) for Finanzen (milestone 6).

## Ready for release

Nothing yet. 0.1 (decision 16) needs reading in the worker, photos and files, and sharing, with no stopgap in the app.

## Only on the old PC (not on GitHub)

- The owner's Paperless token file `~/.config/receipts-probe/paperless.env` (keys PAPERLESS_URL, PAPERLESS_TOKEN, PAPERLESS_IP): on the dev VM the owner writes it again himself when Paperless import (milestone 4) starts.
- `probe/` (git-ignored milestone-0 probe, dropped) and the empty folder `~/.local/share/receipts-probe/`: not needed.
- Nothing else: no keys, no test data, no deploy.

## Notes

- After 1b/1c: plan the AI tools (decision 17, read and change, review-light), learning (3), Paperless (4).
