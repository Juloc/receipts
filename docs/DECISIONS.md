# receipts (Belege): decisions

One sentence per decision, with its reason. Newest at the end.

1. **Nothing is taken over from FullWorth; the receipts are read again from Paperless** (owner, 2026-12-11). FullWorth's receipts came from Paperless anyway, so nothing is lost.
2. **1.0 is keep and find, items and prices, and the link to a booking; Paperless is in 1.0, Amazon and deadlines are later** (owner, 2026-12-11). These are what the household uses every week.
3. **Reading goes from cheap to expensive: own algorithm, then AI with the text, then AI with the photo; what the person confirms teaches the algorithm** (owner, 2026-12-11, "gute OCR ... wenn unsicher durch KI verbessern ... das nächste Mal ohne KI"). Costs fall over time and nothing depends on a provider.
4. **Photos are read with RapidOcrNet (PaddleOCR models through ONNX Runtime)** (owner's yes, 2026-12-11, C-13). It was clearly more accurate on receipts than Tesseract in the research and runs in pure .NET; it is measured on about 20 receipts before the build relies on it.
5. **eBon PDFs are read from their text layer with PdfPig** (owner's yes, 2026-12-11, C-13). Pure .NET, gives words with positions, no native tool in the image.
6. **Text recognition is built in Belege first, as a marked stopgap reported to base** (owner, 2026-12-11, C-14). paper will need it too; it becomes a shared part once a second app needs it, and Belege does not wait.
7. **When unsure, the AI first gets the recognised text; the photo only when that is not enough** (owner, 2026-12-11). Text works with base's AI client today and costs little.
8. **An AI result is a proposal: it always waits in "to check"; only the own algorithm confirms by itself.** The owner's words call it an improvement proposal, and learning must come from the person, never from a guess (FullWorth rule R11).
9. **Capabilities follow base CONTRACT §4 (2026-11-30): a pair key, `person=<hub sub>` as a filter, and the consumer filters and tests that person B never sees A's rows.** This is the owner's rule in base; it replaces the consent-per-person design of earlier notes.
10. **Everything learned is the person's own (shops they taught, signs, line and token fixes, items); only built-in chains and their layout profiles are shared, and a profile holds no item text** (review 2026-12-11, replacing the first wording). Learned fixes and items show what a person bought, which another person in the household must not see (base DATA-03).
11. **Only the receipt's owner links it to bookings, and only to their own; a person a receipt is shared with sees no Finanzen data.** CONTRACT §4 promises each person only their own linked data.
12. **Paperless's own OCR text is its own rung, judged like a photo, never like a born-digital text layer.** It is Tesseract output of a scan.
13. **Auto-confirm needs a third number that agrees (VAT table or the paid amount) besides the receipt equation, and never applies to a possible duplicate.** A misread line and a misread total can agree with each other.
14. **The Paperless address is set by an administrator; each person stores only their token.** The server sends a token to that address, so it must not be anyone's choice (SSRF).
15. **A receipt may be linked to a booking of an account that is shared with the person in Finanzen** (owner, 2026-12-11: "ich und meine frau managen alles zusammen also ich sollte auch belege auf ihr konto buchen können"). Finanzen answers such a booking to every person who may read it, marked `shared: true` and carrying the asking person's `sub` as `person`; this needs an exception in base CONTRACT §4 ("a provider never returns a share"), which the owner decided here.
