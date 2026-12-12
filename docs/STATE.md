# receipts (Belege): state

**Working again since 2026-12-12** (milestone 1a and the measurement). Heavy jobs of Finanzen and Belege share one lock: `flock /home/juloc/projects/finance-wt/.heavy.lock devq nice -n 10 <command>`.

## Done

- Scope agreed with the owner: [SCOPE.md](SCOPE.md). Decisions: [DECISIONS.md](DECISIONS.md). Stock-taking: [INVENTORY.md](INVENTORY.md). Research: [research/](research/).
- Architecture draft 2: [ARCHITECTURE.md](ARCHITECTURE.md), with the AI read tool `receipts_list` (section 6a, built after 1a) and base requests 1 to 9.
- Pages chosen by the owner (Belege A, Beleg A): [PAGES.md](PAGES.md).
- Repository `Juloc/receipts` (private), branches `main` and `dev` (the generated app), base synced to `2.0.0-dev.71`.

## Where it stands

- **Milestone 1a** ([plans/m1a-app-and-receipts.md](plans/m1a-app-and-receipts.md)) is written on branch `m1a` (pushed, not merged). The build is green; the first check found three faults, fixed in 608454a; the second check is pending. Not yet looked at in the browser.
- **Milestone 0** ([plans/m0-measure.md](plans/m0-measure.md)): 30 receipts fetched and read by OCR into `~/.local/share/receipts-probe/data` (outside the repository, mode 700). The rough parse and `results.json` were changed after that read and have not been run; the report is missing.
- The owner's Paperless token is in `~/.config/receipts-probe/paperless.env` (mode 600). Delete it when the probe is done.

## Next

1. The check green, then the pages at 375 and 1440 px, light and dark; merge `m1a` into `dev`.
2. Milestone 0: rebuild the probe image, read again, report; write `research/m0-measure.md`; go or no-go for RapidOcrNet. Remove the image `receipts-probe:m0` afterwards.
3. Build `receipts_list`; plan 1b (photos and files) and 1c (sharing).
