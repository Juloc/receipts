# receipts (Belege): scope

Status: **agreed with the owner on 2026-12-11** (two forms in the chief chat). Questions and background: [SCOPE-QUESTIONS.md](SCOPE-QUESTIONS.md); the stock-taking of FullWorth: [inventory/](inventory/).

## What it is

Belege keeps every receipt of the household: a photo, PDF or scan becomes a receipt with shop, date, total and its items, searchable for years, and linked to its booking in Finanzen. It runs on its own (own sign-in); other apps only add comfort.

## Version 1.0

**Keep and find.** Every receipt with its original (image or PDF), shop, date and total; search and filters across all receipts.

**Items and prices.** Every line of a receipt: name, quantity, unit, amount. Discounts and deposit (Pfand) are negative lines. A price history per item. (This is the line format already agreed with Finanzen; the owner chose "items and prices" for 1.0.)

**Link to a booking.** Belege proposes the matching booking from Finanzen and the person confirms. The boundary below holds.

**Ways in:**
- Photo with the phone, one or several photos for a long receipt.
- Upload a PDF or image, and share into Belege from another app on the phone (for example an eBon PDF).
- Paperless: Belege reads Paperless **directly and read-only** and keeps its **own copy** of each original, so it works without Paperless. When the app `paper` exists, Belege switches to paper's capability.

**Reading a receipt (the owner's words, 2026-12-11): a good algorithm first, AI only when unsure, and learning.**
- Belege reads every receipt with its own text recognition and parser, without AI. eBons (PDFs with text) take the same path.
- Every result carries a certainty. When the parser is sure, no AI is used.
- When it is unsure, Belege asks the AI through the JulOS gateway for an improved proposal. Images need an API-key provider there (the Codex bridge takes no images); this costs per receipt and stays within a daily limit.
- What the person confirms teaches the parser (for example per shop), so the same kind of receipt is read without AI the next time.
- The choice of the text-recognition engine is made in the architecture; a new package needs the owner's yes (C-13).

**Checking.** Belege confirms a receipt by itself when it is sure (for example the item lines add up to the total). Otherwise the receipt waits in "to check" for the person.

**People.** Each person has their own receipts; a receipt can be shared with the household. This fits the shared accounts in Finanzen.

**Old data.** Nothing is taken over from FullWorth. Its receipts came from the Paperless import; Belege imports them from Paperless again.

## Boundary with Finanzen (agreed 2026-11-27 and 2026-11-30)

- A receipt is a **link** to one or more bookings, held by Belege and confirmed by the person. Finanzen offers the booking search (date, amount, merchant) and stores nothing of Belege. Belege proposes the match.
- No split lines from receipt items in 1.0. A cash receipt creates no booking.
- Each app keeps its own categories and merchants.
- Capabilities: Belege uses `finance.bookings` v1; Belege provides `receipts.documents` v1. Details in [SCOPE-QUESTIONS.md](SCOPE-QUESTIONS.md) ("Finanzen in detail") and finance `docs/ARCHITECTURE.md` 19 and 19.3a.

## Later (not 1.0)

- Return and warranty deadlines with reminders.
- Amazon orders, never with the Amazon password (a data export or invoice PDFs; the path is decided then).
- Switch from direct Paperless to the app `paper`.
- Bought items into `pantry`'s stock; prices for Gehalt ("earnings against prices"), each as a capability agreed with that app's chief.
- A proposed split of a booking from the items, which the person applies in Finanzen.
- E-mail in (forwarded eBons).

## Out

Bookkeeping, budgets and taxes (Finanzen), a price comparison across shops, offers and leaflets, loyalty cards.

## Open for the architecture

- Text-recognition engine and how the parser learns (per shop templates or rules), and how certainty is measured.
- Products: a catalogue with aliases and barcodes, or item names with learned categories only.
- Which price analyses 1.0 shows beyond the price history.
- Retention of originals and of the raw reading results.
- One list and one editor instead of FullWorth's two of each (inventory `pages.md` section 5).
