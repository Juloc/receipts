# FullWorth receipts inventory: pages, features, routes (as of main @ 070db14e, 0.90.0)

Method: read only. Sources: NavigationCatalog.cs, Pages/Purchases + Pages/Receipts, wwwroot/pages/purchases/*, wwwroot/pages/receipts/*, other wwwroot files that call purchase routes, backend *Endpoints.cs under Modules/Purchases and Modules/Paperless, route-surface.txt, docs, GitHub issues. Nothing was run. Behaviour comes from code and German strings. Paths are relative to the FullWorth repo root. "Routes" are path stems as the JS calls them (`api/...`). No personal data.

Size: pages/purchases is 13 files, 3040 JS lines + 1018 CSS. pages/receipts is 11 files, 3946 JS lines + 439 CSS. Plus 268 lines of server-side share target in the Web project.

## 1. Menu entries

Both entries sit in the "Finanzen" group of the sidebar (`src/FullWorth.Web/Navigation/NavigationCatalog.cs:42-43`, mirrored in `src/FullWorth.Web/wwwroot/app/menu.js:23-24`). Neither one is a bottom-bar quick target. Neither has sub-pages in the catalog.

| Group | Entry (label key -> German) | Address | Razor page | Script |
|---|---|---|---|---|
| Finances | `nav.purchases` -> "Käufe" | `/purchases` | `src/FullWorth.Web/Pages/Purchases/Index.cshtml` | `wwwroot/pages/purchases/entry.js` |
| Finances | `nav.receipts` -> "Belege" | `/receipts` | `src/FullWorth.Web/Pages/Receipts/Index.cshtml` | `wwwroot/pages/receipts/entry.js` |

Addresses outside the menu:

| Address | Where | Content |
|---|---|---|
| `/purchases#purchase=<id>` | `wwwroot/pages/purchases/page.js:217` | opens the review view of one purchase (deep link used by the Belege page) |
| `/share/receipt` (POST), `/share/receipt/{token}`, `/share/receipt/{token}/import` | `src/FullWorth.Web/Modules/Purchases/ShareReceiptEndpoints.cs:12,26,51` | PWA share target: share photos/PDFs from the phone into FullWorth |

Inside the "Käufe" page there is a second tab bar with no own address: Käufe / Artikel / Produkte / Analysen (`wwwroot/pages/purchases/articles-workspace.js:117`).

## 2. Pages

### 2.1 Belege `/receipts` (intake and reading queue)

- Purpose: take receipts in and watch the server read them.
- Shows: four tabs with counters: Warteschlange (queue), Verlauf (history), Zu prüfen (needs review), Fehlgeschlagen (failed) (`Pages/Receipts/Index.cshtml`). Table per tab with different columns (`wwwroot/pages/receipts/page.js:227-232`): file/merchant, live stage ("KI liest den Beleg", "Texterkennung läuft", ...), who read it ("Digitales PDF · lokal, keine KI", "KI (GPT)", "Texterkennung · keine KI"), why that reader was chosen, date, item count, amount, "Ansehen" link to `/purchases#purchase=<id>`. Polls fast while something runs, slow when idle (`page.js:1-5`). Infinite scroll.
- Actions:
  - Primary "Beleg scannen": file picker for images and PDFs (`entry.js:19`).
  - "Mit Kamera": own live camera with edge detection, auto capture, long-receipt mode that stitches strips (`receipt-camera.js`, `receipt-vision.js`, `receipt-stitch.js`), manual crop with four handles (`receipt-adjust.js`). Photos from the phone camera app are straightened too (`receipt-photo.js`).
  - "Belege importieren": bulk import dialog (see below).
  - Bulk select in "Zu prüfen": confirm selected (each checked against its sum, `page.js:161-187`). In "Fehlgeschlagen": retry selected (`page.js:189`).
- Dialogs:
  - Scan-Set ("Ein Beleg · mehrere Seiten"): collect several photos/PDFs for ONE receipt, reorder, remove, crop, add more, then "Analysieren". Shows progress by stage, "Im Hintergrund", retry on failure (`receipt-scan-set.js:96-148, 254-404`).
  - Import dialog with three tabs (`receipt-imports.js:36-60`): Dateien (many files, one file = one receipt, "Direkt analysieren"), Paperless-ngx (connect with URL + API token, test, filter builder with AND/OR, brackets, fields like type/correspondent/tag/dates/custom fields, raw query, presets, hourly auto-import per preset, preview with selection list, "Neue importieren"), Importordner (server-side folder, preview, import). Below: "Letzte Importe" with batch cards: pause, resume, start pending, retry failed, undo import, per-item details and start (`receipt-imports.js:800-852`, `receipt-import-batch-details.js`).
- Routes: receipt-scan (counts, jobs list/create/get, retry), receipt-imports (upload, batches, batch actions, folder), paperless (connection, test, options, presets, preview, import), purchases/{id}/confirm, purchases/{id}/receipt.
- Prefs: none found.
- State: works. Most polished part of the area. Code comments cite #129 (show OCR vs AI honestly).

### 2.2 Käufe `/purchases`, tab "Käufe" (default)

- Purpose: list of all purchases (scanned receipts, Amazon orders, manual ones).
- Shows: filters Quelle (all / Beleg / Amazon) and Umfang (all / Zu prüfen (n) / Nicht verknüpft (n)) (`Pages/Purchases/Index.cshtml`). Table: merchant with icon, order id for Amazon, date, item count, source, tag "Prüfen" or "Nicht verknüpft", amount (`page.js:128-173`). Infinite scroll, 40 per page.
- Actions: click row -> review view. Bulk select unconfirmed -> "Bestätigen" (`page.js:192`). Action bar extra: "Amazon verbinden / synchronisieren / neu verbinden" (`page.js:52-58, 228-239`).
- Dialogs:
  - Amazon (`page.js:241-368`): sign in with Amazon e-mail and password inside FullWorth, then OTP or "approve on other device"; when connected: sync 90 days / 1 year / all, disconnect, sync history with "Rückgängig" per run.
  - Review view (see 2.3).
- Routes: purchases (list, counts), purchases/amazon/* (status, connect start/complete, sync, sync-runs, rollback, connection DELETE).
- State: works. Manual purchases show as "Beleg" in the source column (`page.js:154`) and the source filter has no "manual" option.

### 2.3 Review view ("Beleg prüfen") - full-screen dialog from the Käufe list

- Purpose: check one receipt and walk through the review queue without leaving (`review.js:1-8`, `openReview` at `review.js:42`).
- Shows: receipt drawn as paper ("Bon") next to the original image/PDF pages; on phones a switch Bon / Original / Geteilt (`review.js:80-83`, remembered in localStorage `fullworth.reviewMode`). Reader notes and duplicate warnings at the top (`review.js:246-261`). Lines with name, quantity, price, category, flag reasons ("Kein Preis", "Von der Auslese markiert"). Sum block: item sum, receipt total, difference, chip "Summe stimmt" / "Differenz ...". Bank block: linked amount or "nicht verknüpft". Price history per line ("Eigene Historie: Median ... · n Käufe", `review-tools.js:49-69`). For Amazon: payments, gift card balance, returns/refunds (`review-tools.js:92-118`).
- Actions: edit a line in place (name, quantity stepper, line price, optional pack size + unit, category combobox) (`review.js:477-504`); save; confirm / "Bestätigen & weiter"; skip / back (arrow keys, swipe); auto-link bank booking or pick from candidates (`review-tools.js:190-219`); Amazon: link extra payment, set gift card amount, link/unlink refund to a booking; menu: "Alles bearbeiten …" (opens workspace 2.5), "In Paperless ablegen" (send as PDF to Paperless, confirm, not undoable, `review-tools.js:18-45`), "Beleg löschen" (bank booking stays).
- Routes: purchases/{id}, reconciliation, receipt-sources, amazon-details, items (PUT), confirm, DELETE, auto-link, match-candidates, link, amazon-payment-candidates/-links, amazon-nonbank-payment, amazon-refunds/*, receipt-scan/jobs?scope=review (reader notes), paperless/uploads/{id}, intelligence/prices/purchase-items/{id}, categories.
- State: works. This is the main editing path the owner uses ("wer 367 Belege zu prüfen hat", `review.js:2`).

### 2.4 Tab "Artikel" (inside Käufe)

- Purpose: a second purchase list "mit stabilen Artikeln, Produkten, Zahlungen und Dokumenten" (`articles-workspace.js:158-195`).
- Shows: search box, review state (all / Zu prüfen / Bestätigt), linked (all / Verknüpft / Nicht verknüpft), "Merkliste" checkbox, refresh; rows with merchant, date, item count, document count, state chip, star, amount.
- Actions: "Manuellen Kauf anlegen" (merchant, date, total, currency, notes, visibility) (`articles-workspace.js:197-224`); open workspace (2.5); "Fristen" (warranty/return deadlines 30/90/365 days) and "Export" (CSV, JSON, XLSX, ZIP with documents) added by `articles-advanced-actions.js:54-90`.
- Routes: purchases/paged, purchases/manual, purchases/warranty/upcoming, purchases/export.
- State: works, but duplicates the Käufe list with another route (`paged` vs list) and other filters. Search exists only here.

### 2.5 Purchase workspace dialog ("Alles bearbeiten")

- Purpose: edit everything about one purchase (`openPurchaseWorkspace`, `articles-workspace.js:225-294`).
- Shows and edits: header fields (merchant, date, time, total, currency, receipt no., invoice no., payment method, subtotal, discount, deposit, tax, notes), visibility (FullWorth Space / Privat), bookmark; line items with many fields (name, OCR name, brand, barcode, category, quantity, unit, unit price, line total, deposit, line type product/deposit/discount/coupon/fee/tip/shipping/tax/unknown, warranty end, return deadline, serial number) (`articles-workspace.js:296-317`); reconciliation card (item vs receipt, receipt vs payment, "Differenz bewusst akzeptieren"); payments (link from candidates, remove); documents (upload, view); confirm; delete.
- Per line: "Name korrigieren" (optionally for all same lines and future receipts), "Produkt zuordnen" (search or create product), "Produkt lösen", "Retoure" (record a return, link to an income booking) (`articles-advanced-actions.js:143-196`).
- Added by other modules after the dialog opens (event `fullworth:purchases-ui-changed`): tags (pick/create/remove), document OCR ("OCR neu", "OCR-Verlauf", apply an extraction run), discounts card (add/edit/delete structured discounts with type, item, label, coupon code; delete sends purchase back to review) (`discount-actions.js`), receipt sources viewer (all pages, items per source) (`receipt-source-review.js`), currency-safe payment picker (`articles-advanced.js:72-120`).
- Routes: purchases/{id}/workspace, summary, visibility, bookmark, items (POST/PATCH/DELETE), items/{id}/correct-name, match-product, unlink-product, returns, reconciliation/accept-difference, payment-candidates, payments, documents (+content, extract, extractions), apply-extraction, tags, api/tags, discounts, receipt-sources, products, categories, transactions?direction=income.
- State: works, but half of it is bolted on by DOM injection from four modules ("Adapter ... IDs are captured from the existing list interactions (with Resource Timing as a fallback ...)", `articles-advanced.js:13-16`). Read-only mode exists when access is "read". Product is shown as a raw id (`articles-workspace.js:315`).

### 2.6 Tab "Produkte" (inside Käufe)

- Purpose: product catalogue of the space "mit Preisverlauf und Grundpreisen" (`articles-workspace.js:534-550`).
- Shows: search, product rows (name, brand, purchase count, last price; savings "statt X" added by `price-insights.js:33-53`), "Gelernte Kategorien" block below (text, category, n/m, "Übernehmen") (`articles-workspace.js:552-607`).
- Actions: new product; open product dialog: rename, edit brand/category/units/notes, archive/restore, aliases add/remove, barcodes add/remove incl. camera barcode scan (`articles-advanced-actions.js:280-418`), merge into another product, price history with "Bestätigte Preise" / "Preis & Ersparnis" card (`price-insights.js:77-103`).
- Routes: products (list, create, get, PATCH, DELETE, restore, aliases, barcodes, merge), product-learning/category-suggestions (+accept).
- State: works. Learning block was wired late (#177).

### 2.7 Tab "Analysen" (inside Käufe)

- Purpose: spending from confirmed purchases (`articles-workspace.js:661-674`).
- Shows: totals (spend, purchase count, ...), top categories, products, brands, merchants, price changes, possible shrinkflation. Added cards: "Erkannte Ersparnis" (savings by type and merchant, `price-insights.js:109-144`), "Persönliche Preisentwicklung", "Warenkorbtrend", "Wiederkauf-Prognose" (`advanced-insights.js:29-80`).
- Routes: purchase-analytics (overview, by-category, by-product, by-brand, by-merchant, price-changes, personal-inflation, basket-trend, restock-forecast?horizonDays=90), and `purchase-analytics/discount-analytics`.
- State: mostly works. No period picker (all-time). The savings card calls `api/purchase-analytics/discount-analytics` (`price-insights.js:122`), but the backend maps `/api/purchases/discount-analytics` (`src/FullWorth.Backend/Modules/Purchases/PurchaseCaptureEndpoints.cs:79`, route-surface.txt:257). The error is swallowed (`price-insights.js:142`), so the card likely never shows. Not verified at runtime.

## 3. Cross-page features

| Feature | Where | What it does | State |
|---|---|---|---|
| Global search | `wwwroot/app/global-search.js:35-82` | loads all purchases (`api/purchases`, no limit) and searches merchant/date client-side; result goes to `/purchases`, not to the purchase | works, coarse |
| Share into the app | `wwwroot/manifest.json:11-30`, `src/FullWorth.Web/Modules/Purchases/ShareReceiptEndpoints.cs` | phone "share" of images/PDFs -> pick space -> creates and starts a scan job -> redirect `/purchases?sharedReceiptJob=<id>` | half-built: nothing reads `sharedReceiptJob`; page is plain English HTML; `docs/FRONTEND_ARCHITECTURE.md:35` calls it "a public link, opened without an account" but the code requires login |
| Sharing with another person | `PurchaseAuthorizationStore.cs:432-446`, workspace visibility select | no per-receipt sharing. A purchase is visible to all members of its FullWorth Space unless "Privat"; it is hidden if linked to a bank booking on an account the viewer does not own. Writers vs readers decided by account ownership | works, implicit |
| Export | `articles-advanced-actions.js:83-90`, `PurchaseExportService.cs:24-40` | CSV, JSON, XLSX (sheets Purchases + Discounts), ZIP with documents; respects private purchases. Also "Tabellen - Buchungen, Konten, Käufe" in the wealth export (`features/wealth-portability.js:113`) | works; only reachable from tab Artikel |
| Notifications | `wwwroot/pages/notifications/page.js:19-43`, `Modules/Notifications/PurchaseNotificationWorker.cs` | types `purchase_review`, `purchase_scan_failed`, `purchase_unmatched` (receipt/amazon, last 14 days), `purchase_return_deadline` (3 days ahead), `purchase_warranty_deadline` (30 days ahead) | works (shown on the finance notifications page) |
| Price history per line | `review-tools.js:49-69` | median of own past prices for the same item | works |
| Price index | `wwwroot/pages/compensation/purchasing-power.js:66` | `purchase-analytics/price-index` feeds "Verdienst gegen Preise" on the Gehalt page, not on any receipt page | works; crosses into Gehalt (#231 names this capability) |
| Discounts | `discount-actions.js`, analytics savings card | structured discount rows per purchase; `Purchase.DiscountAmount` is "a derived mirror" (`discount-actions.js:1`) yet editable in the workspace header | half: two places to edit, savings card route mismatch |
| Advanced insights | `advanced-insights.js` | personal inflation, basket trend, restock forecast | works, only in tab Analysen |
| Product learning | `articles-workspace.js:552-607`, `correct-name` with "applyToSimilar" | category suggestions from repeated manual assignments; name corrections that apply to future receipts | works |
| Grocery categories | `wwwroot/pages/categories/grocery-offer.js:24-30` | preview/apply finer grocery categories for receipt items, from the Kategorien page | works; lives on a finance page |
| Warranty / return deadlines | item fields (`articles-workspace.js:311-313`), "Fristen" dialog (`articles-advanced-actions.js:64-80`), notifications | per item warranty end, return deadline, serial number | works, but fields only in the workspace, not in the review view |
| Returns | `articles-advanced-actions.js:143-196`; Amazon refunds in `review-tools.js:104-118` | item returns linked to an income booking; Amazon refunds linked separately | two models for one idea |
| Tags | `articles-advanced-actions.js:101-140` | free tags per purchase | works; no filter by tag anywhere |
| Bank link (finance side) | `wwwroot/pages/transactions/page.js:569,1277,1551,1720-1760` | filter "Mit Beleg", receipt marker, "view receipt" link, split a booking by purchased items | works; this is the main Belege <-> Finanzen seam |
| Tax evidence | `wwwroot/pages/tax/review-extra.js:92-132`, `tax/page.js` | tax suggestions from purchases/items; upload a receipt as evidence | crosses into Finanzen/Steuern |
| Paperless finds for payslips | `wwwroot/pages/compensation/paperless-finds.js:10,167` | Gehalt page reuses the receipt Paperless connection and presets; tells the user to connect under Belege -> Importieren | shared connection, crosses into Gehalt |
| AI digest counts | `wwwroot/pages/settings/intelligence/digests.js:59-60` | "Offene Artikel", "Offene Belege" counters in the AI console | minor |
| Dashboard widget | spec `docs/UI_UX_SPEC.md:600-611` | scan action + latest purchases, spend by merchant/category, "unmatched transactions that may need a receipt" | not built (no purchase code in `pages/dashboard`) |

## 4. Route surface

`tests/FullWorth.Backend.Tests/Architecture/route-surface.txt` has 651 routes. 148 of them belong to this area (grep for purchase, receipt, product, paperless, amazon, discount, tags), plus 3 share-target routes in the Web project that are not in that file.

| Group | Routes | Backend file(s) | Notes |
|---|---|---|---|
| Purchases core (list, counts, get, create, update, delete, paged, manual, summary, confirm, bookmark, visibility, merchant, workspace, receipt file, export, warranty/upcoming, refine-grocery) | 20 | PurchaseAuthorizationEndpoints, PurchaseLifecycleEndpoints, PurchaseWorkspaceEndpoints, PurchaseMerchantEndpoints, PurchaseExportEndpoints, PurchaseCaptureEndpoints | two lists (`/` and `/paged`); `POST /` and `PUT /{id}` have no caller in the UI |
| Items (replace all, add, patch, delete, reorder, correct-name, match/unlink product, returns x3) | 10 + 1 | same + PurchaseMetadataEndpoints | `items/reorder` unused |
| Payments and reconciliation (match-candidates, link, auto-link, payments CRUD, payments/auto-link, payment-candidates, reconciliation, accept-difference x2, financials x2, allocations/from-purchase) | 14 | PurchaseAuthorizationEndpoints, PurchaseWorkspaceEndpoints, PurchaseDiscountDetailsEndpoints | three link paths (link, payments, amazon-payment-links); financials, payments/auto-link, from-purchase, accept-difference DELETE unused |
| Documents and extraction | 9 | PurchaseDocumentEndpoints, PurchaseReceiptSourceEndpoints | `documents/.../pages/{page}`, `POST /{id}/extraction` unused |
| Receipt scan queue (`receipt-scan`, jobs, sources, start, retry, counts) | 12 | ReceiptScanQueueEndpoints, PurchaseCaptureEndpoints | the job "sources" editing routes (5) and old `POST /receipt-scan` have no UI caller; `start` only from the share target |
| Receipt imports (upload, batches, batch actions, folder) | 12 | ReceiptImports/ReceiptImportEndpoints | batch actions called through a variable action name |
| Paperless | 14 | Paperless/PaperlessEndpoints (group `/api/purchases/receipt-imports/paperless`), ReceiptImportEndpoints | 2 of them push a receipt to Paperless (uploads/{id}); preset `run` used only by the Gehalt page |
| Amazon | 16 | Amazon/AmazonIntegrationEndpoints, PurchaseCaptureEndpoints | 7 connection/sync + 8 per-purchase payment/refund; `POST /import/amazon` (file import) has no UI |
| Products + product learning | 18 | ProductEndpoints, ProductLearningEndpoints | `products/match`, `products/{id}/history`, `product-learning/products/{id}/aliases` unused |
| Discounts | 5 | PurchaseDiscountEndpoints, PurchaseDiscountAnalyticsEndpoints | `/api/purchases/discount-analytics` is called under a wrong path (see 2.7) |
| Purchase analytics + price | 12 | PurchaseAnalyticsEndpoints, PurchaseAdvancedInsights, intelligence prices | `products/{id}/merchants` unused; `price-index` only used by Gehalt |
| Tags | 6 | (purchase tags + `/api/tags`) | `DELETE /api/tags/{id}` unused |
| Share target (Web, not in route-surface) | 3 | `src/FullWorth.Web/Modules/Purchases/ShareReceiptEndpoints.cs` | see section 3 |
| Authorization | (cross-cutting) | PurchaseAuthorizationEndpoints maps 10 of the core routes through `PurchaseAuthorizationStore` (space member + private flag + account ownership) | the file name says "authorization", the routes are plain list/get/link |

About 25 of the 148 routes have no caller in the frontend (rough grep of all wwwroot JS; dynamic paths checked by hand).

## 5. Half-built, duplicated, confusing - and what the owner said

Half-built or likely broken:
- Savings card calls a route that does not exist under that path (2.7).
- Share target lands on `/purchases?sharedReceiptJob=...` and nothing picks that up; no feedback where the shared receipt went (section 3).
- Dashboard purchase widget and "likely receipt" prompts from the spec (`docs/UI_UX_SPEC.md:600-611, 1059-1070`) do not exist.
- Scan-job source editing (add/reorder/replace/delete pages of a job) exists on the server only; the UI builds the set locally before upload.
- Amazon file import (`POST /api/purchases/import/amazon`) has no UI; `docs/PRODUCT_DECISIONS.md:153` points to `docs/AMAZON_IMPORT.md`, which is not in `docs/`.
- No period picker on Analysen; tags cannot be filtered; search only in tab Artikel.

Duplicated:
- Two purchase lists: tab Käufe (`api/purchases`, source/scope filter) and tab Artikel (`api/purchases/paged`, search/review/linked/bookmark filter).
- Two "needs review" lists: Belege -> "Zu prüfen" and Käufe -> "Zu prüfen", each with its own bulk confirm (`receipts/page.js:161`, `purchases/page.js:192`).
- Two editors for one purchase: review view (line editor, `review.js`) and workspace (`articles-workspace.js`), with different item fields (pack size only in review; warranty/serial/brand/barcode only in workspace).
- Three ways to link a bank payment: `link` + `match-candidates` (review), `payments` + `payment-candidates` (workspace), Amazon payment links.
- Two return models: item returns and Amazon refunds.
- Two receipt viewers: review "Original" pane and workspace "Belegquellen".
- Discount total editable in the header and as structured rows, although the header value is "nur ein Spiegel".
- Two "Belege" in naming: the menu says Belege for the intake page, but the first tab inside Käufe is labelled "Käufe" while its key is `receipts` (`articles-workspace.js:14`).

Confusing structure:
- The Käufe page is a small list (`page.js`, 375 lines) with a large layer added later by DOM injection through `gpt-normal.js` and events. Comments say so: "loaded as a side effect by gpt-normal.js so the existing compact receipt/Amazon flow can stay untouched" (`articles-workspace.js:8-10`). `docs/OPEN_ITEMS.md:24` lists "consolidate the remaining layered Purchase/Wealth helper modules" as still open.
- Stale comment: switching tabs hides the action bar because "Scannen, Importieren und Amazon gehoeren zum Reiter Belege" (`articles-workspace.js:139-140`), but scan and import moved to the /receipts page.
- The Paperless connection lives in the receipt import dialog but is also used by the Gehalt page.
- Amazon sign-in asks for the Amazon password inside FullWorth (server-side browser automation, `docs/PRODUCT_DECISIONS.md:142-160`).

What the issues and docs say:
- Juloc/FullWorth#231 (decided): FullWorth becomes three apps; Belege = "Bons, Käufe, Positionen und Preise, Händler, Amazon, Import aus Paperless". Capabilities: Belege reads Finanzen bookings to link a receipt; Gehalt reads Belege prices ("Verdienst gegen Preise"); Finanzen reads Belege sums for analysis, tax and pension. Start fresh, import data later.
- Juloc/FullWorth#202 (open concept, decision pending): asks what purchase, order, receipt, item and payment mean; which item attributes must be searchable; how multiple payments, partial deliveries, returns, vouchers and refunds work; phone photo -> OCR -> review flow; storage, encryption, sharing and deletion of receipts; how wrong OCR/AI gets corrected and learned; which product/merchant analytics are really needed. Two directions offered: model purchases apart from bookings and link them, or a narrow receipt/item flow with more sources later.
- Juloc/FullWorth#211 (open concept): which external sources are really wanted and used; how Amazon should be imported (automation, export, e-mail, manual); Paperless document types and rights; sync frequency, duplicate rules, conflict display; which adapters can wait.
- Juloc/FullWorth#129 (closed): owner wanted to always see whether OCR or AI read a receipt, the current step, honest progress (no fake percent), the preview visible while reading, retry on error. Built on the Belege page.
- Juloc/FullWorth#141 (closed): receipt and Amazon imports could not be undone; now batch undo and Amazon sync undo exist.
- Juloc/FullWorth#127 (closed): Paperless import overloaded Paperless; wanted limited parallelism, backoff, pause/resume.
- Juloc/FullWorth#128 (closed): one canonical receipt record for Paperless, file and camera; idempotent import; keep source details and the reading path.
- Juloc/FullWorth#177 (closed): 39 routes without callers; in this area by-merchant, category suggestions and discount-analytics were wired up afterwards; it also found three different reconciliation calculations for the same purchase and an unused second purchase API without permission checks (now removed).
- Juloc/FullWorth#121 (closed): wanted one searchable category tree combobox everywhere (used in the review line editor).
- `docs/PRODUCT_DECISIONS.md:130-140`: OCR and AI must both be possible and pluggable; keep receipt files and back them up; one booking can split into several purchases and items; each item has its own category; reconciliation must explain every difference; a shopping list/planner is deferred.
- `docs/UI_UX_SPEC.md:1072-1089` (flow): capture -> extraction -> side-by-side review -> edit -> link booking -> reconcile -> confirm; always show bank amount, receipt total, item total and the difference; a legitimate difference must be confirmed explicitly, never hidden.

## 6. Open questions for the scope

1. One list or two? Merge Käufe and Artikel into one purchase list with search and filters?
2. One editor or two? Is the review view ("Bon" + original) the only editor, with the rare fields (warranty, serial, barcode, brand, documents) as a details section?
3. Belege vs Käufe: is the intake queue its own page, or a state ("reading", "to review", "failed") of the one list?
4. Which sources go into the first version: camera/photo, file upload, PWA share, Paperless import, import folder, Amazon? Is Amazon via password + browser automation still wanted, or an export/e-mail path?
5. Pushing a receipt to Paperless ("In Paperless ablegen"): keep?
6. Products: is a product catalogue with aliases, barcodes, merge and barcode scan needed, or only item names with learned categories?
7. Which analytics matter: spend by merchant/category/product/brand, price changes, shrinkflation, personal inflation, basket trend, restock forecast, savings by discount? Which are first-version?
8. Discounts: structured discount rows, or only a line type "discount" on items?
9. Warranty and return deadlines with reminders: in scope? Serial numbers?
10. Returns and refunds: one model for shop returns and Amazon refunds?
11. Tags and bookmarks: keep? If yes, filterable?
12. Bank link: with Finanzen as a separate app, does Belege only read bookings over a capability, and who owns item splits of a booking (today done on the Finanzen transactions page)?
13. Sharing: is "space vs private" enough, or should one receipt be shareable with one other person? Who may edit?
14. Tax evidence and the grocery category refinement: stay in Finanzen and read Belege, or move?
15. Export formats: which ones (CSV, JSON, XLSX, ZIP with files)?
16. Notifications: which of the five purchase_* types are wanted, and where are they shown once Belege is its own app?
17. Price index for Gehalt: which numbers does Belege have to offer as a capability?
