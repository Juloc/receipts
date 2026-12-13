# Belege's part of the family search (plan, 2026-12-13)

Base's plan: `base/docs/PLAN-SEARCH.md` (sections 2 and 5, "Each app"). Belege is a **live** app: it queries its own tables at search time, with the generated `tsvector` column it already has (`001_receipts.sql`). Built when base tags `SearchKind`, `SearchField`, `ISearchProvider` and the generated `Search`, `Query`, `SearchKinds` services; nothing of it before (no stopgaps).

## Kinds

| Kind | Name key | What a hit is | `href` |
|---|---|---|---|
| `receipts.receipt` | `search.kind.receipt` | one receipt the person may see (own or shared, `visible_receipts`) | `/r/{id}` |
| `receipts.item` | `search.kind.item` | one item of the person's own catalogue (decision 10: never another person's) | `/items/{id}` (milestone 7; until then the kind is not declared) |

`receipts.receipt` — title: the shop's name (or "Unbekannter Laden"); line: day, total, state in words, number of lines.

| Field | Type | Flags |
|---|---|---|
| `shop` | text | filter, sort |
| `day` | date | filter, sort |
| `total` | money | filter, sort |
| `state` | enum (`reading`, `to_check`, `confirmed`, `failed`) | filter |
| `kind` | enum (`receipt`, `invoice`, `order`) | filter |
| `shared` | bool (shared with me, not mine) | filter |
| `item` | text (any line's name: matches when a line contains the words) | filter |

`receipts.item` — fields `name` (text, filter, sort), `last_price` (money, sort), `last_day` (date, sort), `shop` (text, filter).

## Rules

- Every statement names the person: receipts through `visible_receipts(person)`, items and lines only of the person's own receipts (DATA-03). A shared receipt shows its head, never the sharer's items.
- No field is secret; no hit carries a booking of Finanzen (decision 11).
- Permission: the app's read permission, as the pages have.
- The AI tools of decision 17 (read and change) are separate services; search only reads.
