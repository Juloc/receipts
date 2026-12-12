# Text recognition for receipts: research (2026-12-11)

Web research only, nothing installed or measured. Versions were looked up on 2026-12-11 and must be looked up again before they are chosen (C-17).

## Recommendation

1. **Photos:** RapidOcrNet (NuGet, about 4.2.0; PaddleOCR PP-OCRv5 Latin models through ONNX Runtime; pure .NET; Apache-2.0). It was more accurate than Tesseract on receipts in the benchmarks found (character error rate about 20 % against 34 % on SROIE, a vendor benchmark on GPU with English receipts).
2. **Tesseract 5.5** (NuGet `TesseractOCR`, not the old `Tesseract` wrapper, unmaintained since about 2021) only as a second opinion, or not at all.
3. **eBon PDFs:** read the text layer, no OCR. PdfPig (pure .NET) gives words with coordinates, from which the parser builds its own lines and columns; `pdftotext -layout` (poppler, GPL, a native tool) is the alternative. Compare both on about 10 real eBons.
4. **Preparation:** turn by EXIF, grey, scale to about 1500 to 2500 px width, a little contrast. OpenCvSharp is not needed (RapidOcrNet brings SkiaSharp). Long receipts: cut into overlapping strips (about 1500 px high, 100 px overlap), drop the doubled lines.
5. **Learning per shop:** a shop profile (recognised by its header or shop id) with column rules, discount, deposit and total patterns; corrections stored as pairs (OCR line, right line) and turned into replacement rules. The sum check decides whether a result is trusted. No Python helper is needed.

## Not shown by the research

- CPU time and accuracy of RapidOcrNet on this server and on German receipts: measure with about 20 receipts.
- Model file sizes, the RapidOcrNet licence text, a Linux test.
- PP-OCRv6 (PaddleOCR 3.7, June 2026) is supported by RapidOcrNet but not shipped with it.

## Sources

- https://www.nuget.org/packages/RapidOcrNet and https://codeberg.org/BobLd/RapidOcrNet
- https://github.com/PaddlePaddle/PaddleOCR/releases
- https://huggingface.co/PaddlePaddle/latin_PP-OCRv5_mobile_rec
- https://github.com/tesseract-ocr/tesseract/releases, https://www.nuget.org/packages/tesseractocr
- https://imagetotable.ai/references/receipt-ocr-benchmark-results (vendor benchmark)
- https://arxiv.org/abs/2604.25176 (retail bill benchmark on CPU)
- https://github.com/UglyToad/PdfPig/releases
