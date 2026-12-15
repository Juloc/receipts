# Changelog

Versions follow SemVer. The version stands in `Directory.Build.props`.

## Unreleased (milestone 2, branch m2: the pure part)

- Page fixes: a stale save keeps its version and is refused again, with a reload link; a person who may only read gets no form, bar or "you can confirm" notice; the receipt editor has its own page budget; one separator in the sub line; the delete question names a receipt without a shop; struck lines stay struck after an error; "Foto" is the primary action of the list on a phone and in the empty state.

- Base 2.0.1-dev.6. Backend fixes: a confirmed receipt goes back to "to check" when a save leaves a reason; Confirm and Accept refuse the wrong states; a unit price over 8 whole digits and "1.234.56" are field errors; "today" follows the person's zone; the app's colour is also in the app definition.

- Reading fixes R1 to R18: an AI rung never confirms by itself; the lowest confidence counts every amount in the sum; shop names match whole words; the day is the date next to a time or after the total; a second different total is `total_twice`; unit prices with up to 4 decimals; more quantity, change, currency, tax-key and minus forms; one reconciliation of the sums; the corpus test also checks shop, day, paid and every line.
- The number parser, the receipt parser (lines in, a parsed receipt out) and the checks of "Sure" with their reason codes, in German and English; the Beleg page shows the reasons a reading stored and a link to a possible duplicate.
- The job queue, the reader and the worker come from the base and are not in this branch.

## 0.1.0

- Made from base 2.0.0-dev.70 with `new-app.sh`.
- Receipts by hand: the list by day (Belege), the editor with head, lines and sums (Beleg), accept a difference, confirm, delete.
