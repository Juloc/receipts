# Changelog

Versions follow SemVer. The version stands in `Directory.Build.props`.

## Unreleased (milestone 2, branch m2: the pure part)

- The number parser, the receipt parser (lines in, a parsed receipt out) and the checks of "Sure" with their reason codes, in German and English; the Beleg page shows the reasons a reading stored and a link to a possible duplicate.
- The job queue, the reader and the worker come from the base and are not in this branch.

## 0.1.0

- Made from base 2.0.0-dev.70 with `new-app.sh`.
- Receipts by hand: the list by day (Belege), the editor with head, lines and sums (Beleg), accept a difference, confirm, delete.
