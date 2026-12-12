# Milestone 0: measure text recognition (plan, 2026-12-11)

Goal: before the build relies on decisions 4 and 5, know on about 20 of the owner's real receipts from Paperless: CPU time, peak memory, which scanned PDFs PdfPig cannot give an image for, and how often a rough sum check already agrees. Architecture: [../ARCHITECTURE.md](../ARCHITECTURE.md) sections 1 and 3.

## Rules for this milestone

- **Real receipts never enter a repository** (C-06). Data lives only in `~/.local/share/receipts-probe/` (mode 700). The probe code lives in `probe/` of this folder and contains no receipt, no address, no token.
- **The Paperless token** is in `~/.config/receipts-probe/paperless.env` (mode 600), written by the owner himself: `PAPERLESS_URL=…` and `PAPERLESS_TOKEN=…`. The probe reads it at run time; it is never printed, logged, copied or passed on a command line (env file into the container with `--env-file`). Only GET requests.
- **Heavy work only through `devq nice -n 10`** (C-08, M-02): the build and the run each as one devq job. The container: `--label agent.chat=receipts`, `--memory 1g --cpus 1`, removed afterwards with its image (C-21).
- **Output with numbers only.** The report names no shop, item, amount, date or document id; receipts are "receipt 01" to "receipt 20".

## Files

```
probe/
  Probe.csproj          net10.0 console; packages RapidOcrNet, PdfPig (versions looked up on nuget.org that day, C-17), SkiaSharp only as RapidOcrNet brings it
  Program.cs            commands: fetch | read | report
  Paperless.cs          list + download, GET only, no redirects, URLs built from PAPERLESS_URL + fixed paths
  Prepare.cs            EXIF turn, grey, scale by width to 1200 px, strips of 1500 px with 100 px overlap
  Ocr.cs                RapidOcrNet wrapper: words with box and confidence
  PdfText.cs            PdfPig: digital test (≥ 40 letters/digits, no image > 20 % of the page), words with boxes, embedded page images
  RoughParse.cs         lines from boxes; prices in the block above the total word (SUMME | ZU ZAHLEN | TOTAL); Σ prices = total?
  Dockerfile            sdk:10.0 build, aspnet:10.0 runtime (as base's template), non-root
```

## Steps

1. **fetch:** list document types and tags (names only, to the console, so the chief can choose the query with the owner); then fetch a **varied set of about 30** (the owner's wish: many different and also poor receipts): at most 2 per correspondent, spread over the years, photos and PDFs, and about a third poor ones (Paperless `content` under 150 characters or with a high share of non-alphanumeric characters): original (≤ 25 MiB, magic bytes checked) and `content` into the data folder.
2. **read:** for each document, one at a time: PDF → digital test → PdfPig words, else embedded images (record "no image" and the image format, e.g. JBIG2/CCITT, when that fails; record `/Rotate`); image → Prepare → RapidOcrNet. Measure wall and CPU time per receipt, peak resident memory of the process (`/proc/self/status` VmHWM), mean and lowest word confidence over price tokens. Write lines with boxes to the data folder.
3. **rough parse:** per receipt, for own OCR and for Paperless's `content`: total found?, Σ item prices = total?
4. **report:** a table per receipt (kind, pages, path digital/ocr, ms, MB, confidences, total found, sums agree — own and Paperless, poor yes/no) and the totals, separately for poor and normal receipts; written to `docs/research/m0-measure.md` by the chief after checking it holds no receipt content.

## Done when

- The table exists for at least 15 receipts.
- Go for RapidOcrNet if: median time per receipt ≤ 15 s on one core, peak memory ≤ 700 MB, and own OCR finds the total at least as often as Paperless's text. Otherwise the chief brings the numbers to the owner.
- The data folder stays; probe container and image are removed.
