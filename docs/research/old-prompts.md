# The owner's earlier prompts and plans: what Belege takes (2026-12-11)

Read from the archived projects `paperless-codex` and `finance-2025` (shallow clones, read only, deleted afterwards).

## paperless-codex `server-v3.mjs`

It is a **document scanner for Paperless**, not a receipt reader: one call per document returns title, date, correspondent, type, tags, storage path, custom fields, `fullText`, `ocrConfidence`, `language`, `summary`, `confidence`, `warnings`; strict schema, every key required, `additionalProperties: false`.

What Belege takes:
- **Never guess.** The two German rules, word for word: "Wenn Zeichen oder Wörter wirklich unleserlich sind, verwende [unleserlich] statt eine plausible Zeichenfolge zu erfinden." and "Nicht raten." Numbers, amounts and dates are transcribed especially strictly.
- **Known values first.** Existing entries (there: correspondents, tags) are sent with their id, and the model must return the `existingId` when one fits; a new name only when nothing fits. For Belege: the person's known shops and item names go along, and the answer refers to them.
- **Validation after the call:** a date that is not `YYYY-MM-DD` is dropped; a field below confidence 0.65 is dropped; an unknown id is dropped; names are matched against existing ones (exact normalised, then a similarity threshold) before anything new is created.
- PDFs were rendered at 150 dpi (at most 20 pages); a cut-off is a warning.

## finance-2025 `docs/PURCHASES_PLAN.md`

The flow capture → read → check → categorise → link → confirm; AI and OCR output is evidence, not truth; one receipt is one job even for several photos; the receipt equation `subtotal − discounts + deposit + rounding = total`; deposit, tax and rounding are not discounts; a confirmed difference is bound to a fingerprint of the receipt's state; manual decisions are never overwritten by a later reading.

**Learning there** (code in `finance-2025`, the same as FullWorth's later): merchants by exact normalised name, then by alias (substring, longest wins); item aliases per merchant; learned mappings by exact normalised identity, never wildcard rules. No learning of receipt layouts existed; Belege's learning parser is new.
