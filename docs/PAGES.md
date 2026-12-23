# Pages: how Belege looks (owner, from 2026-12-12)

**Chosen on 2026-12-12:** Belege **A · rows by day**, Beleg **A · two columns** (phone: tabs "Bon" and "Positionen"). Foto and Teilen were shown as one draft each, without objection. The drafts: Juloc/ui-designer branch `receipts-drafts`, `designer/src/live/receipts/` (the chosen ones are `belege-a.html` and `beleg-a.html`). Before that choice: The owner looks at clickable drafts with made-up data (phone 375 px and wide, light and dark) and chooses; only what he chooses is built (C-10, the family's practice as in Finanzen). Base's family look and parts only; the app's own colour is the one thing of its own.

## Rules for every page

- One list and one editor, never two of each (FullWorth's lesson, INVENTORY).
- Actions in the floating bar at the bottom (base `ActionBar`), not at the top.
- A receipt being read shows its real step and who reads it ("Text wird erkannt", "KI liest", issue 129); never a fake percent.
- Money: the amount right-aligned; the euro as its sign ("23,47 €", as the drafts show), any other currency as its code (decision 25).
- Made-up shops and items in every draft (C-06).

## The pages built (owner's choices of 21 and 22 Dec 2026)

The drafts are pictures; the pages are base's parts. List **A by day**, receipt **A two columns**, original **A and B together** (`DocView` small in the receipt, a tap opens it in the whole window), photo **C one step**, bin **B a page of its own**, a delete goes to the bin without a question, with Undo. Addresses and what each page does: [ARCHITECTURE.md](ARCHITECTURE.md) section 5.

## Milestone 1 pages

### Belege (`/`)

The person's receipts, own and shared, newest first.

- **Row:** shop (or "Unbekannter Laden"), day, total; second line: number of items, state tag, "geteilt" or the sharer's name, the booking mark (later).
- **State chips** above: Alle · Zu prüfen (with a count) · Wird gelesen · Fehler. "Zu prüfen" is the place the person works through.
- **Search** by shop and item; a **period** step (month).
- **Bar:** "Foto" (primary), "Datei", "Von Hand". On a phone the frame shows "Foto" as the icon beside the title and the other two behind the three dots; "Von Hand" opens the empty form and stores nothing before "Speichern"; the empty list has no keys of its own.
- **Drafts:** A · rows by day (Heute, Gestern, with the day's sum), B · a plain explorer table with a side panel showing the receipt, C · tiles with a small picture of the receipt.

### Beleg (`/r/{id}`)

One editor for reading, checking and changing.

- **Original** and **lines** side by side on a wide screen; on a phone two tabs ("Bon", "Positionen"), opening on "Positionen".
- **Head:** shop (pick or type), day, time, payment, kind (Kassenbon, Rechnung, Bestellung).
- **Lines:** name, quantity and unit, unit price, amount; a discount, a deposit and a deposit return as their own lines with a negative or positive amount, marked by kind; lines the AI wrote marked; add, delete, move a line.
- **Sums box:** total of the receipt, sum of the lines, the difference; why it waits (fixed reasons in words); "Differenz akzeptieren".
- **Bar:** "Bestätigen" (primary); in "⋯": Nochmal lesen, Mit KI lesen, Teilen, Löschen.
- **Booking row** (milestone 6, drawn as a placeholder): proposals from Finanzen, "Ja, das ist sie".
- **Drafts:** A · two columns (original left, lines right), B · original on top folding away, lines below, C · lines only, the original in a dialog.

### Foto (`/capture`)

- The phone's camera through the file field; several photos in order ("Foto 1 von 3"), a small strip of the taken photos with "löschen" and "nach vorn"; "Fertig" makes one receipt.
- On a wide screen: the file drop instead.
- One draft, with its phone and wide view.

### Teilen (dialog on Beleg)

- The household's persons with a switch each, and "darf ändern".

### Einstellungen (`/settings`)

- Milestone 1: base's cards (look, AI). Paperless and "Gelernt" come in milestones 3 and 4 and are drawn then.
