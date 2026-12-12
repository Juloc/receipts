# receipts (Belege): state

**Paused on 2026-12-12** (owner's decision, relayed by the JulOS chief: Finanzen and its family wait while JulOS, the main apps, To-Do and Calendar come first). Pick up only when the owner or the JulOS chief says go on.

## Done

- Scope agreed with the owner: [SCOPE.md](SCOPE.md). Decisions 1 to 15: [DECISIONS.md](DECISIONS.md).
- Stock-taking of FullWorth: [INVENTORY.md](INVENTORY.md) and [inventory/](inventory/). Research: [research/](research/).
- Architecture draft 2, after an Opus review: [ARCHITECTURE.md](ARCHITECTURE.md).
- Agreed with Finanzen (19.2, 19.3a: `person=` filter, shared-account bookings), Gehalt (Gehalt builds the Paperless reader, Belege the text-recognition module), paper (answers P1 to P5 and P7 in the shared notes) and base (all 8 requests on its list; tag `v2.0.0-dev.69` announced).

## Where it stopped

- **Milestone 0** ([plans/m0-measure.md](plans/m0-measure.md)): the probe code is written in `probe/` (not built to the end, not run). It waited in devq when the pause came. No receipt was fetched; the data folder `~/.local/share/receipts-probe/data` is empty. The probe image is removed; no container is left.
- The owner's Paperless token is in `~/.config/receipts-probe/paperless.env` (mode 600, written by him). It stays for the restart; delete it if the probe is dropped.
- No repository yet (`Juloc/receipts` is created in milestone 1, from base `v2.0.0-dev.69` or later).

## Next, when it goes on

1. Look up base's newest tag and the state of Finanzen, Gehalt and paper again (C-17).
2. Restart milestone 0 with a Sonnet build agent from the plan (varied set of about 30 receipts, a third poor; count umlauts and turned pages), through devq.
3. Check the numbers, write `research/m0-measure.md`, go or no-go for RapidOcrNet.
4. Plan milestone 1 exactly, then build.
