# receipts (Belege): stock-taking of FullWorth's receipt part

FullWorth at release 0.90.0, read only, no data opened. The details are in three files; this page says what each holds and what Belege takes from it, measured against [SCOPE.md](SCOPE.md).

| File | Holds |
|---|---|
| [inventory/pages.md](inventory/pages.md) | menu, pages, route surface (about 143 routes), what is half-built or duplicated, the owner's issues |
| [inventory/capture-and-sources.md](inventory/capture-and-sources.md) | every way in, the scan pipeline, the three readers, Paperless, Amazon, files, background jobs, tests worth copying |
| [inventory/data-and-rules.md](inventory/data-and-rules.md) | 27 tables, amounts, quantities, discounts, deposit, duplicates, review and auto-confirm, the rules R1 to R22 |

## What FullWorth's part is

About 16 800 lines of C#, 8 750 lines of web code and 9 800 lines of tests. One durable scan job per receipt, two worker lanes: a fast lane that reads one digital PDF page with `pdftotext` and a text parser (trusted at confidence 0.85, when the sums add up), and an AI lane (Codex CLI with vision, serial) with Tesseract as the fallback. Tesseract results are never confirmed automatically.

## What Belege takes over

- **The rules R1 to R22** (`data-and-rules.md` section 3), each from a real defect. Most important for 1.0: one number parser without culture (R1), one payment link model (R2), one reconciliation calculation (R5), shares never above the booking (R6), deposit is not a discount (R13), prices only from confirmed receipts (R18), pack size apart from the name and the raw name kept (R19), magic bytes (R20), never log receipt content (R21), OCR text kept only for a limited time (R22).
- **The text parser's ideas:** read only above the total line, known chains give the merchant, certainty from whether the sums add up, one digit repaired lowers it.
- **Several photos of one long receipt:** sources in order, items carry their source, overlaps merged by the longest identical run of lines.
- **The AI request:** one call with all pages, a strict JSON schema with every field nullable, "invent nothing", warnings for contradictions. FullWorth's schema is in `capture-and-sources.md` section 2; the owner's proven German prompt is in the old project `paperless-codex`.
- **Paperless reading:** list by query, download the original, retries with backoff, at most two requests at a time, a baseline of the last seen document. New: Paperless already holds an OCR text for every document; Belege can read it instead of running its own OCR.
- **The flow the owner asked for** (issue 129): always show whether OCR or AI read a receipt, the real current step, the preview while reading, retry on error.

## What Belege does not take over

- The data (owner, 2026-12-11): Belege starts empty and reads Paperless again.
- Two lists, two editors, three ways to link a payment, two return models (`pages.md` section 5): Belege has one of each.
- The Codex bridge and its logins; Amazon with password and browser automation.
- The write-back to Paperless, the folder inbox, the notifications of FullWorth.
- Jobs without a retry limit, drafts and orphan files never cleaned up.
