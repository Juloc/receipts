# Milestone 2: reading (plan, 2026-12-13)

Branch `m2` from `dev` (after `m1a` is merged). Architecture: [../ARCHITECTURE.md](../ARCHITECTURE.md) section 2 (`002_reading.sql`), section 3 (the reading ladder, the parser, the checks), section 1 (packages, untrusted bytes). Decisions: [../DECISIONS.md](../DECISIONS.md).

## Done when

- **Migration `002_reading.sql`** exactly as in section 2.
- **The queue:** jobs with lease, version guard, at most 3 attempts (after 1 and 5 minutes), one live job per receipt, results kept in `read_runs` when the receipt moved on, as section 3 says. Built on base's job queue if base 2.0.0 has one (look in `base/` first); otherwise a marked stopgap (`// STOPGAP(base): job queue, base request 6`).
- **`Reading/ReceiptParser.cs`**, pure logic, steps 1 to 6 of section 3, with the one culture-free number parser.
- **The checks** of section 3 ("Sure"), each failing check a stored reason code shown on the Beleg page in German words; auto-confirm through the same reconciliation as a manual confirm; duplicates go to `to_check` with "Vielleicht doppelt" and a link.
- **Rung `text`** with PdfPig (package already approved by the owner for Belege; look up the newest stable version on NuGet on the day, C-17; add it to `Directory.Packages.props`): the digital test, words with boxes, lines from boxes.
- **Rung `ocr`: an interface and a worker that ends the job with code `ocr_absent` (receipt to `to_check`)**. The RapidOcrNet engine is added only after milestone 0 says go; do not add RapidOcrNet, ONNX or SkiaSharp now.
- The list shows the real reading state of a receipt being read (section 5, "Wird gelesen" with its step).
- **A made-up corpus** under `tests/` of at least 25 receipts as text lines (with boxes where the rung needs them): supermarkets, a drugstore, a bakery, quantity and weight lines before and after the item, discounts, deposit and return, a VAT table, cash and card, and the must-not-confirm cases (one-line receipt, sums agree but VAT table and paid differ, a repaired digit, a year misread, an unknown shop, a duplicate). Made-up shops and amounts only; no real receipt in the repository.
- Tests (pure logic and what protects): the parser on the corpus; each check alone; the queue's lease, stale version and attempts; nothing of a receipt's content in a log line (R21).
- `base/tools/check.sh` (through `devq nice -n 10`) green.

## Not in this slice

The OCR engine (after milestone 0), learning (3), Paperless (4), AI (5), Finanzen (6). No page beyond the reading state and the reason codes on existing pages.
