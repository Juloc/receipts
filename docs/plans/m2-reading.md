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

## Exact shapes (chief, 2026-12-13)

Base 2.0.0 has **no** job queue: build it here as a stopgap (`// STOPGAP(base): job queue, base request 6`). Folders: `Logic/Reading/` (pure logic and the queue's SQL), `Workers/` (the background services).

```csharp
// Logic/Reading/Words.cs
public sealed record Word(string Text, float X, float Y, float W, float H, float Confidence, int Page);
public sealed record TextLine(int No, string Text, IReadOnlyList<Word> Words, float MinConfidence);   // Confidence 1 for a text layer
public static class Lines { public static IReadOnlyList<TextLine> FromWords(IReadOnlyList<Word> words); }  // step 1 of the parser

// Logic/Reading/Numbers.cs: the one culture-free parser (R1): "1,29" "-0,50" "1.234,56" "2 x 1,29" "0,734 kg"; "1.29" only when no comma form exists on the receipt
public static class Numbers { public static bool TryAmount(string s, out decimal value); public static bool TryQuantity(string s, out decimal q, out string? unit); }

// Logic/Reading/ReceiptParser.cs (pure; steps 2 to 6)
public sealed record ParsedLine(string Kind, string Name, decimal? Quantity, string? Unit, decimal? UnitPrice, decimal Amount, char? TaxLetter, int[] SourceLines);   // Kind as receipt_lines.kind
public sealed record VatRow(char? Letter, decimal Rate, decimal Net, decimal Tax, decimal Gross);
public sealed record ParsedReceipt(string? ShopName, Guid? ShopId, DateOnly? Day, TimeOnly? Time, string? ReceiptNo,
    decimal? Total, decimal? Subtotal, decimal? Rounding, decimal? Paid, IReadOnlyList<ParsedLine> Lines, IReadOnlyList<VatRow> Vat,
    IReadOnlyList<int> Unclassified, bool DigitRepaired, float MinPriceConfidence);
public sealed record ShopSign(Guid ShopId, string Kind, string ValueNorm);
public static class ReceiptParser { public static ParsedReceipt Parse(IReadOnlyList<TextLine> lines, IReadOnlyList<ShopSign> signs); }

// Logic/Reading/SureChecks.cs (pure): every failing check is one code, in this order
//   sum_mismatch, no_cross_check, too_few_lines, unclassified, shop_unknown, day_out_of_range, low_confidence, digit_repaired, maybe_duplicate
public sealed record CheckContext(string Rung, bool ShopHasProfile, DateOnly UploadDay, Guid? DuplicateOf);
public static class SureChecks { public static IReadOnlyList<string> Reasons(ParsedReceipt p, CheckContext c); }
//   "may auto-confirm" = Reasons is empty AND (Rung == "text" OR ShopHasProfile). No profiles exist before milestone 3: ShopHasProfile is false for now.

// Logic/Reading/ReadQueue.cs (SQL as in section 3; every write fenced by the lease)
public sealed record ReadJob(Guid Id, Guid Receipt, Guid Owner, string Rung, Guid Lease, int Attempts);
public static class ReadQueue {
  public static ValueTask EnqueueAsync(SqlTx tx, Guid receipt, Guid owner, string rung, CancellationToken ct);   // one live job per receipt
  public static ValueTask<ReadJob?> TakeAsync(SqlTx tx, string rung, DateTimeOffset now, CancellationToken ct);    // for update skip locked, lease 5 min
  public static ValueTask<bool> FinishAsync(SqlTx tx, ReadJob job, string? nextRung, CancellationToken ct);       // false when the lease is gone
  public static ValueTask FailAsync(SqlTx tx, ReadJob job, string code, DateTimeOffset now, CancellationToken ct); // retry after 1, then 5 min; 3rd → failed, receipt to_check (has lines) or failed
}

// Logic/Reading/IRung.cs
public sealed record RungInput(Guid Receipt, Guid Owner, IReadOnlyList<(Guid FileId, int Position, string Path, string Type)> Sources);
public sealed record RungResult(string Engine, IReadOnlyList<TextLine>? Lines, string? Code, string? NextRung);   // Code e.g. not_digital, ocr_absent
public interface IRung { string Name { get; } Task<RungResult> ReadAsync(RungInput input, CancellationToken ct); }
//   TextRung (PdfPig; Logic/Reading/TextRung.cs): digital test per page; not digital → NextRung "ocr". OcrRung: always Code "ocr_absent".

// Workers/ReadingWorker.cs: one BackgroundService per IRung; take → read (60 s cancel) → parse → checks → write (only while the receipt is reading/to_check with the version read) →
//   read_runs row (lines and result as jsonb) → auto-confirm through ConfirmReceipt's reconciliation, or to_check with the reasons stored.
```

**Where the reasons are stored:** in `receipts` if 001 has a column for them (look), else a new column `reasons text[]` in 002 (add it to ARCHITECTURE section 2 in the same commit). **The enqueue seam:** branch m1bc leaves the line `// M2: enqueue the first reading job here` in its `FinishCapture`; you add a public `ReadQueue.EnqueueAsync` and a test service `StartReading` used by tests; the chief wires the two at the merge.

**Corpus:** `tests/Receipts.Tests/Corpus/*.txt`, one receipt per file, the text lines as printed, a header comment with the expected total, lines count and expected reason codes (empty = sure). Boxes for the text rung come from a small helper that lays lines out at fixed heights. **Tests:** `NumbersTests`, `LinesTests`, `ReceiptParserCorpusTests` (theory over the corpus), `SureChecksTests` (each code alone), `ReadQueueTests` (lease expiry counts an attempt, stale lease cannot write, stale version keeps only read_runs, one live job, 3 attempts), `LogTests` (a run logs no line text or amount).

**How the chief checks:** the check green; the corpus results; a made-up digital PDF through the worker in the running app; the list's reading state and the reasons on Beleg at 375 and 1440 px, light and dark.

## Change (chief, 2026-12-13, later): base's OCR module

Base builds `Base.Ocr` (v2.0.1-dev.3): `IOcr.ReadAsync(path, mediaType, ct) -> Result<OcrResult(Lines, Engine "pdf_text"|"ocr", Pages)>`, `OcrLine(Text, X0, Y0, X1, Y1, Confidence, Page)`; it does the digital test, PdfPig and RapidOcrNet. So Belege adds **no** OCR package: `Logic/Reading/IOcrSource.cs` copies that shape as a marked stopgap (default: code `ocr_absent`), one rung `ReadRung` stores `text` or `ocr` from `Engine`, a `TextLine` is made from one `OcrLine` (no `Word`, no `Lines.FromWords`). At the base sync the stand-in goes and `Base.Ocr` is referenced. Milestone 0's probe is dropped: base measured about 2 s per 24 MP photo; the quality on real receipts is measured with the app itself.

## Change (owner, 2026-12-13): no stopgaps

The owner forbids stopgaps and copies of base parts. Every "stopgap" above is dropped: the share target, the job queue and the OCR come only from base (asked for: base requests 5, 6, 7 and `Base.Ocr`) and are wired after base tags them. Until then this slice builds only what needs no missing base part.

## Change 22 Dec (reading built on base's queue and OCR)

Base now has the durable job queue (`Jobs.QueueAsync` inside the write, `IJobHandler`, `BaseAppOptions.UsesJobs`, decision 739) and `Base.Ocr` (`AddBaseOcr`, `IOcr.ReadAsync`). The reading uses both and builds none of its own: **no** `read_jobs` table, no `ReadQueue`, no `IRung`/workers, no `IOcrSource` stand-in. What is built: migration `002_reading.sql` (only `read_runs`; `reasons` was in 001); `Workers/ReadReceiptHandler` (job kind `receipt.read`, key = receipt id, payload `{version}`, 3 tries, 60 s cancel per file); `Logic/Reading/ReadMap` (pure: lines of all originals, rung `text` only when every original was digital) and `ReadStore` (the statements); the job is queued in `FinishCapture`; one base notification when a read receipt lands in `to_check` or `failed` (texts `notify.check`, `notify.failed`, link `/r/{id}`). Failure codes (`ocr_unreadable`, `ocr_too_large`, `ocr_too_many_pages`, `ocr_timeout`, `no_source`, `read_failed`) are stored in `reasons` of a `failed` receipt and shown with the other reasons. `StartUpload` makes an empty receipt and queues nothing; the job is queued when "Fertig" says the originals are in. Not built: the AI rung, learning, Paperless, "Nochmal lesen" (confirmed receipt back to `to_check`), the 90-day clearing of `read_runs.lines`.
