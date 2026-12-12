# receipts (Belege): scope questions (first draft, 2026-11-27)

Status: **answered on 2026-12-11; the agreed scope is [SCOPE.md](SCOPE.md).** This file keeps the questions and the agreed details with Finanzen. The stock-taking of the old app is in [INVENTORY.md](INVENTORY.md).

## What receipts is (working idea)

receipts keeps **every receipt of the household**: a photo, PDF or online order becomes a receipt with shop, date, total and its items, readable and searchable for years. It knows what was bought, when, where and for how much, and what can still be returned or claimed under warranty. It works on its own (own sign-in, no other app needed); opened through JulOS it is signed in at once. Other apps read from it or are told about a receipt through small interfaces.

It replaces the receipt part of FullWorth (the "Einkäufe" area: scan, purchases, products, prices, discounts, Paperless and Amazon import). Finanzen already calls this app **Belege**.

## Questions for the owner

### A. The old app

1. **Is anything taken over from FullWorth?** For Finanzen the answer was "nothing". For receipts the old data are images and confirmed items, which cannot be fetched again from a bank. Options: nothing (start empty) / the receipts with their images and items, once, through an export file / only the images, read again by the new app.

### B. What it is for

2. **What matters most?** Keep receipts (find one again, proof) / know what things cost (items, price history per product, discounts) / returns and warranty (deadlines, reminders) / match receipts to bank bookings / all of it.
3. **Which receipts?** Shop receipts (groceries, drugstore) / online orders / invoices for bigger things (electronics, furniture, craftsmen) / everything with a total.
4. **Who?** The owner alone / the owner and the second person as one household / more of the family, each with private receipts plus shared ones.

### C. How a receipt gets in

5. **Ways in:** photo with the phone (several photos for a long receipt) / share from another app on the phone / PDF upload / e-mail forwarding / from `paper` (today Paperless) / Amazon orders / by hand.
6. **How exact?** Shop, date and total only / plus every item with price / plus quantity, unit price, pack size, discounts and deposit (Pfand).
7. **How much checking?** He confirms every receipt / the app confirms by itself when it is sure and asks only when unsure / never asks.

### D. Reading images (AI)

8. **Which reader?** The JulOS gateway with an API key (OpenAI or Anthropic; the Codex bridge takes **no images**; costs per receipt, within a daily limit) / text recognition on the server only (Tesseract, free, weaker on items) / both: local first, AI when unsure or on request.

### E. Other apps

9. **Finanzen:** a receipt is only a **link** to its booking (proposal, below) / a receipt also splits the booking by item categories / a cash receipt becomes a booking.
10. **pantry:** bought food goes into the stock by itself / after he confirms / not at all.
11. **paper:** receipts keeps its own images / the originals live in `paper` and receipts keeps only the data and a link / invoices in paper, shop receipts in receipts.

## Open boundaries with other apps (not decided by receipts alone)

| App | Boundary to settle | receipts' proposal |
|---|---|---|
| `finance` (Finanzen) | Does a receipt become a booking? | **A link only.** receipts holds the reference to the booking(s); Finanzen stores nothing of receipts and shows a receipt through a read capability. No split lines from items in 1.0; later at most a proposal that the person applies in Finanzen. A cash receipt has no booking. Categories and tags are separate in each app (collections stay in Finanzen). **Agreed with the finance chief** (2026-11-27; their design: finance `docs/ARCHITECTURE.md` 3.2 and 19, 2026-11-30); details below. |
| `paper` | Who keeps the original image or PDF? Paperless feeds receipts today. | to be agreed with the paper chief. |
| `pantry` | A receipt lists what was bought | receipts may deliver bought items (and prices) into pantry's stock; pantry never reads receipts' images (pantry's own proposal). |
| `cook` | — | nothing directly; goes through pantry (cook's proposal). |
| `calendar` / `todo` | return and warranty deadlines | receipts may deliver a date ("return by Friday") or a task. |

### Finanzen in detail (capabilities, still to be confirmed by the owner)

- **Belege uses `finance.bookings` v1** (Finanzen provides): search bookings by date, amount and text, and look up a booking by id. The answer is the booking, `replaced` with the new id, or `gone`. Belege proposes a match and the person confirms. A `gone` link shows as a receipt that lost its booking.
- **Belege provides `receipts.documents` v1** (Finanzen uses): `GET /by-booking/{id}` (shop, day, total, lines, a relative link into Belege) and `GET /by-bookings?ids=` (a count per booking id, for the "Beleg" mark and the tax page). No images go through it, only the link. Finanzen stores nothing of Belege.
- **Access:** a pair key (base CONTRACT 4) plus `X-Person: <hub sub>` and a consent per person in the providing app.
- **Agreed with Finanzen on 2026-11-30** (finance `docs/ARCHITECTURE.md` 19.3a): a successor feed `/successors?since=`, so Belege updates links to replaced bookings in one call; every booking carries `merchant` (stable key and name) and the search takes a `merchant=` filter; `day` is the booking day, plus `valueDay` when the bank gives it, and the search takes `from` and `to`; background calls with a stored `sub` are allowed while the person's consent stands, at most 30 per minute per person; the search includes bookings from accounts shared with the person as far as the share allows reading, marked `shared: true`.
- **Belege's side of the file** (agreed the same day; Belege writes it when the architecture is done): lines as `{name, quantity, unit, amount}` with discounts and deposit as negative lines; an optional `bookingAmount` when one receipt is paid in several parts; only confirmed receipts are answered; above 64 KB the lines are cut, with `linesTruncated`; an answer for every id asked, including 0; an optional `kind` (receipt, invoice, order).
- **Belege answers `by-booking` only with receipts** that the asking person may see in Belege.

## Out (proposal)

Bookkeeping and budgets (Finanzen), taxes (Finanzen, later), a full price comparison across shops, offers and leaflets, loyalty cards.
