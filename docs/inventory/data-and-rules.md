# FullWorth RECEIPTS part (Belege): DATA and RULES inventory

Source: FullWorth commit 070db14e (release 0.90.0). Read-only. Code and docs only, no data.
All `file:line` refs are relative to the FullWorth repo root. Short forms:
`P/` = `src/FullWorth.Backend/Modules/Purchases/`, `M/` = `src/FullWorth.Backend/Migrations/`.
The finance side of the links is in the finance inventory, section 6.1 (finance repo,
`docs/inventory/data-and-rules.md`). It is referenced here, not repeated.

Two persistence styles exist: EF entities (`Data/FullWorthDbContext.cs:57-68`) and raw SQL tables
that are "store-backed, not EF" on purpose (scan queue, receipt imports, Paperless, Amazon runs,
`M/20260830221000_AddReceiptScanSources.cs` comment at the top of `Up`).

---

## 1. Entities

Common to almost every table: `Id uuid`, `CreatedAt`, `UpdatedAt`. Money is `numeric(20,8)`,
quantities `numeric(20,6)`, confidence `numeric(5,4)`. String "enums" are free text in the DB
unless a CHECK is named below. Purchases, items, links and documents have NO CHECK on status,
type, source, visibility or currency.

### 1.1 Purchase / receipt

| Table | What it is | Key fields and values | Notes |
|---|---|---|---|
| `Purchases` | One receipt / order / invoice | `FullWorthSpaceId`; `Source` (`receipt`, `manual`, `amazon`; free text); `Merchant` (250), `MerchantId` -> Merchants (SET NULL), `MerchantRaw`; `ExternalOrderId`; `PurchaseDate`, `PurchaseTime`, `TimeZone`; `SubtotalAmount?`, `DiscountAmount?` (mirror), `DepositAmount?`, `RoundingAmount` (signed, not null), `TaxAmount?`, `TipAmount?`, `ShippingAmount?`, `FeeAmount?`, `TotalAmount`; `Currency` (3); `Status` (`captured`, `review`, `confirmed`); `ReviewState` (`needs_review`, `confirmed`); `MatchConfidence`; `ReceiptImagePath` (legacy pointer); `ReceiptNumber`, `InvoiceNumber`, `PaymentMethodText`, `SourceReference`, `Notes` (2000); `IsBookmarked`; `CreatedByUserId`, `PaidByUserId`, `ForWhomUserId`; `Visibility` (`space`, `private`) | `P/PurchaseModels.cs:6-57`; config `Data/FullWorthDbContext.cs:475-517`. UNIQUE (`FullWorthSpaceId`,`Source`,`ExternalOrderId`) at :479. `TransactionId` is a legacy single payment link, FK RESTRICT to Transactions (`P/PurchaseModels.cs:10-13`, `M/20260811214402_MultiUserAndFullWorthSpaces.cs:576-582`). Space FK RESTRICT. `Status` and `ReviewState` overlap; `ReviewState` was added later and back-filled from `Status` (`M/20260830133000_PurchasesArticlesSystem.cs:252`). `captured` = empty draft from the scan queue (`P/ReceiptScanQueueService.cs:100-111`). |
| `PurchaseDifferenceAcceptances` | User accepted a remaining difference | `Kind` (`items`, `payments`), `Amount`, `Reason` (`rounding`, `unknown_line`, `tip_fee`, `unreadable`, `other`), `Note`, `AcceptedByUserId` | UNIQUE (`PurchaseId`,`Kind`) `P/PurchaseArticleModels.cs:169-182`; reasons checked in code only `P/PurchaseWorkspaceService.cs:357-360`. Bound to the amount: a later different difference is not accepted (`P/PurchaseLifecycleService.cs:191-194`). |
| `PurchaseReconciliationConfirmations` | DROPPED. Second, unused way to accept a difference | was bound to a state fingerprint | Never written by the UI, dropped (#177) `M/20260922270000_DropPurchaseReconciliationConfirmations.cs` header. |

### 1.2 Items (Positionen)

| Table | What it is | Key fields and values | Notes |
|---|---|---|---|
| `PurchaseItems` | One line of a receipt | `PurchaseId` (CASCADE); `ProductId?` -> Products (SET NULL); `CategoryId?`; `RawName`, `Name`, `Brand`, `Sku`, `Barcode`, `Asin`; `Quantity` (default 1), `QuantityUnit` (default `piece`); `PackageQuantity?`, `PackageUnit?`, `PackageCount?`; `UnitPrice?` (effective, after item discount), `OriginalUnitPrice?` (only if shown), `BaseUnitPrice?` (per kg/l/m/piece); `TotalPrice` (effective merchandise, deposit NOT included); `DiscountAmount?`, `DiscountLabel?` (mirrors); `DepositAmount?`; `TaxRate?`, `TaxAmount?`; `Currency`; `LineType` (`product` default; also `discount`, `coupon`, `deposit`, `pfand`, `tip`, `shipping`, `fee`, `unknown`); `CategorizationSource` (`none`, `manual`, `rule`, `product`); `ExtractionConfidence`; `IsManuallyCorrected`; `TotalPriceOverridden`; `SortOrder`; `ReturnDeadline`, `WarrantyEnd`, `SerialNumber` | `P/PurchaseModels.cs:59-108`. Line types from `P/PurchaseArticleCalculator.cs:171-188` and `P/Extraction/ReceiptExtraction.cs:322-324`. No CHECK on `Quantity > 0`; code checks it (`P/PurchaseAuthorizationStore.cs:279-283`, `P/PurchaseWorkspaceService.cs:709-716`). Item `Currency` may differ from the purchase currency but reconciliation ignores it. |

### 1.3 Products, aliases, barcodes, learning

| Table | What it is | Key fields | Notes |
|---|---|---|---|
| `Products` | A thing bought again and again | `FullWorthSpaceId` (RESTRICT), `CanonicalName` (500), `Brand`, `DefaultCategoryId` (SET NULL), `DefaultQuantityUnit`, `DefaultPackageQuantity`, `DefaultPackageUnit`, `ImageReference`, `Notes`, `IsArchived` | `P/PurchaseArticleModels.cs:8-28`. Index (space, name), not unique. Merge archives the source (`P/ProductService.cs:433-466`). |
| `ProductAliases` | Text that means this product | `ProductId` (CASCADE), `MerchantId?` (SET NULL), `Alias`, `NormalizedAlias`, `AliasType` (`manual`, `learning`, `rename`, `legacy_learning`, `legacy_category`) | `P/PurchaseArticleModels.cs:30-42`. Index (`ProductId`,`NormalizedAlias`), not unique; duplicates checked in code `P/ProductService.cs:250`. |
| `ProductBarcodes` | EAN/GTIN of a product | `Code` (64), `Standard` (default `unknown`) | `P/PurchaseArticleModels.cs:44-55`. `Code` is UNIQUE over ALL spaces (:46, `Data/FullWorthDbContext.cs:584-588`); see rule R10. |
| `ProductIdentities`, `ProductIdentityAliases`, `PurchaseItemProductLinks` | DROPPED. Older parallel product model with DB triggers that auto-linked items | normalized text, confidence | Created `M/20260830153000_ParityCompletion.cs:37-70`, triggers `M/20260830165000_ProductIdentityLearning.cs`; copied into `Products`/`ProductAliases` and dropped `M/20260831140000_UnifyLegacyPurchaseProductSchema.cs:85-190`. |
| (no table) Product learning | Suggests categories from manually categorized lines | reads `PurchaseItems` with `CategorizationSource = manual`, max 20 000 | `P/ProductLearningStore.cs:16-38`; writes product default category + alias `:87-133`; audited as `product.category.learned`. |
| `Official*Products/Gtins/Aliases` | Knowledge-pack catalogue (Intelligence module) | GTIN, aliases | `src/FullWorth.Backend/Modules/Intelligence/Migrations/20260926120000_RemoveFullWorthCloud.cs:207-230`. Not used by Purchases code (no reference found). |

### 1.4 Discounts and deposit

| Table | What it is | Key fields and CHECKs | Notes |
|---|---|---|---|
| `PurchaseDiscounts` | Source of truth for every discount | `PurchaseId` (CASCADE), `PurchaseItemId?` (SET NULL; null = basket discount), `Type` (`price_reduction`, `percentage`, `coupon`, `loyalty`, `multibuy`, `bundle`, `employee`, `promotion`, `other`), `Label`, `Amount` (positive saved), `Percentage?`, `CouponCode`, `RawText`, `Source` (`manual`, `import`, `codex`, `ocr`, `amazon`), `Confidence` | `P/PurchaseArticleModels.cs:77-103`. CHECK `Amount >= 0` and `Percentage` 0..100 (`M/20260831044500_PurchaseDiscountModel.cs:56-57`). Type list exists twice (`P/PurchaseDiscountService.cs:27-33`, `P/PurchaseDiscountDetails.cs:6-12`). |
| Deposit (Pfand) | Not a table | `Purchases.DepositAmount`, `PurchaseItems.DepositAmount`, or a line with `LineType` `deposit`/`pfand` | Positive, added to the payable total (`P/PurchaseModels.cs:25-26, 90-91`). |

### 1.5 Payments, allocations, refunds, returns

| Table | What it is | Key fields | Notes |
|---|---|---|---|
| `PurchasePaymentLinks` | N:M purchase <-> bank booking, with the share | `FullWorthSpaceId` (RESTRICT), `PurchaseId` (CASCADE), `TransactionId` (RESTRICT), `Amount` (>0), `Currency` (copied from booking), `LinkSource` (`manual`, `legacy`, `amazon`...), `Confidence`, `CreatedByUserId` | UNIQUE (`PurchaseId`,`TransactionId`) `P/PurchaseArticleModels.cs:57-75`, `M/20260830151000_UnifyPurchasePaymentLinks.cs`. DB trigger guards amount, space and over-allocation (rule A4). |
| `PurchaseTransactionLinks` | DROPPED. Amazon's duplicate of the above | `AllocatedAmount` | Merged into `PurchasePaymentLinks` and dropped (`M/20260830151000_UnifyPurchasePaymentLinks.cs`). The C# class still exists (`P/Amazon/AmazonIntegrationModels.cs:41-51`). |
| `PurchaseAllocationLinks` | Provenance: which finance split row was made from this purchase | `TransactionAllocationId` (UNIQUE), `PurchaseId`, `PurchaseDiscountId?` (SET NULL), `AllocationType` (`article`, `deposit`, `discount`, `legacy_discount`, `tip`, `shipping`, `fee`, `rounding`, `remainder`) | `P/PurchaseArticleModels.cs:105-126`; types from `P/PurchaseAllocationBuilder.cs:60-106`, `P/PurchaseWorkspaceService.cs:589`. Lets confirm replace its own splits but never manual ones. |
| `PurchaseItemReturns` | A returned quantity of one item | `PurchaseItemId` (CASCADE), `RefundTransactionId?` (SET NULL), `Quantity`, `Amount` (>=0 in code), `Currency`, `Status` (`refunded`), `Note`, `CreatedByUserId` | `P/PurchaseArticleModels.cs:184-200`; rules `P/PurchaseWorkspaceService.cs:624-646`. |
| `PurchaseRefunds` | Refund seen on an Amazon order | `PurchaseId` (CASCADE), `ExternalRefundId`, `RefundDate`, `Amount`, `Currency`, `Status` (`refund`), `Description`, `TransactionId?` (SET NULL), `MatchConfidence` | `P/Amazon/AmazonIntegrationModels.cs:80-92`, `M/20260830150000_AddAmazonOrderSync.cs:73-93`. Raw SQL only (`P/Amazon/AmazonSqlStore.cs:106-140`). |

### 1.6 Tags / collections

| Table | What it is | Key fields | Notes |
|---|---|---|---|
| `FinanceTags` | A collection ("Sammlung"): trip, project. SAME row is a receipt tag and a booking collection | `Name`, `NormalizedName` (UNIQUE per space), `Color`, `Icon`, `Description`, `StartDate`, `EndDate`, `Status` | `P/PurchaseArticleModels.cs:202-250`. CHECK `Status IN ('active','completed','archived')` and `EndDate >= StartDate` (`M/20260915170000_Collections.cs:37-47`). Period is a hint, not a filter (:232-236). |
| `PurchaseTagLinks` | Purchase in a collection | `PurchaseId`, `TagId`, both CASCADE, UNIQUE pair | `P/PurchaseArticleModels.cs:266-275`. Finance has `TransactionTags` and `BudgetTags` on the same `FinanceTags`. |

### 1.7 Documents and files

| Table | What it is | Key fields and CHECKs | Notes |
|---|---|---|---|
| `PurchaseDocuments` | Canonical receipt archive (file per purchase) | `DocumentType` (`receipt` default, others free), `OriginalFileName`, `MediaType`, `StoragePath`, `Sha256` (indexed), `PerceptualHash` (never filled, found no writer), `PageCount`, `SizeBytes`, `Status` (`uploaded`) | `P/PurchaseArticleModels.cs:128-148`. Trigger mirrors the first receipt path into `Purchases.ReceiptImagePath` (`M/20260830215000_PurchaseReceiptDocumentMirror.cs:20-90`). |
| `PurchaseExtractionRuns` | One OCR/AI run on a document | `Provider`, `ProviderVersion`, `Status` (`processing`...), `ErrorCode`, `ErrorMessageSafe`, `RawResultJson`, `NormalizedResultJson` | `P/PurchaseArticleModels.cs:150-167`. |
| `ReceiptScanJobs` | Queue job, one per purchase | `UserId`, `PurchaseId` (UNIQUE, CASCADE), `Status` (`draft`, `queued`, `processing`, `done`, `error`), `Stage`, `Engine`, `Lane` (null or `ai`), `ReaderVersion`, `Reason` (`digital_pdf`, `digital_unverified`, `scan`, `ai_unavailable`), `Attempts`, `WarningsJson` | `M/20260830193000_AddReceiptScanJobs.cs`, `M/20261105110000_ReceiptScanLane.cs`, `M/20261105100000_ReceiptScanReaderVersion.cs`; constants `P/ReceiptScanQueueModels.cs:3-9`, `P/ReceiptReaders.cs:6-42`. |
| `ReceiptScanSources` | Ordered pages/images of one job | `SortOrder` (UNIQUE per job), `SourceType`, `PageNumber`, `Fingerprint`, `StoragePath`, `PurchaseDocumentId?` (SET NULL) | CHECK `SortOrder >= 0`, `PageNumber IS NULL OR > 0`, `SourceType IN ('image','pdf_page')` (`M/20260830221000_AddReceiptScanSources.cs:21-43`). |
| `ReceiptScanItemSources` | Which page an item came from | PK (`PurchaseItemId`,`ReceiptScanSourceId`), both CASCADE | same migration :52-61. |
| Share-target inbox | Files shared from the phone, waiting to be imported | temp folder per token, bound to the user, 20 min lifetime | Not a table: `src/FullWorth.Web/Modules/Purchases/ShareReceiptEndpoints.cs:155-239`. |

### 1.8 Sharing and authorization

No sharing table. Access is computed per query:
- Must be a member of the space; `Visibility = private` purchases only for their creator
  (`P/PurchaseLifecycleService.cs:285-294`).
- READ also needs: no linked payment, or at least one linked booking in an account the user
  owns or views (`AccountOwners`). WRITE needs the user to be `Owner` of ALL linked accounts
  (same lines; again in `P/PurchaseAuthorizationStore.cs:432-458`). So receipt access depends on finance account permissions.
- The same predicate is copied into many places (duplicate detector, document dedupe, insights...).

### 1.9 Import batches and provenance

| Table | What it is | Key fields and CHECKs | Notes |
|---|---|---|---|
| `ReceiptImportBatches` | One bulk import run (upload, Paperless, folder) | `UserId` (RESTRICT), `SourceType` (`upload`, `paperless`, `folder`), `SourceName`, `Currency`, `Status` (`importing`, `processing`, `completed`, `completed_with_errors`, `failed`, `rolled_back`), `AutoStart`, `CompletedAt`, `PausedAt`, `RolledBackAt` | CHECK `Currency ~ '^[A-Z]{3}$'` (`M/20260901211500_BulkReceiptImports.cs:16-31`); space FK changed to CASCADE (`M/20260916203000_ReceiptImportSpaceCascade.cs`); statuses `P/ReceiptImports/ReceiptImportModels.cs:13-31`. |
| `ReceiptImportItems` | One file/document inside a batch | `ExternalKey` (UNIQUE per batch), `DisplayName`, `SourceReference`, `ContentFingerprint`, `ReceiptScanJobId?`, `PurchaseId?` (no FK), `Status` (`pending`, `queued`, `processing`, `done`, `needs_review`, `skipped_duplicate`, `failed`), `Error`, `SourceDocumentDate`, `SourceMimeType`, `SourceCorrespondent`, `SourceTagsJson`, `SourceText`, `SourceModifiedAt` | `M/20260901211500_BulkReceiptImports.cs:35-57`, `M/20260915220000_ReceiptSourceMetadata.cs`. `SourceText` (OCR full text) is scrubbed after a retention time (`src/FullWorth.Backend/Modules/Import/ImportStagingCleanupService.cs:111-129`). |
| `PurchaseImportLinks` | Immutable: which run created which purchase | PK (`ImportBatchId`,`PurchaseId`), `ImportSource` (`receipt_import` or Amazon run), UNIQUE `PurchaseId` | `M/20260918140000_PurchaseImportRollbackProvenance.cs:33-44`; `P/PurchaseImportProvenance.cs:5-22`. |
| `AmazonSyncRuns` | One Amazon sync run, can be rolled back | `Status` (`running`...), `OrdersRead`, `PurchasesCreated`, `RolledBackAt` | same migration :48-63. |

### 1.10 Paperless and Amazon connection rows

| Table | What it is | Key fields | Notes |
|---|---|---|---|
| `PaperlessReceiptConnections` | One Paperless server per space | PK `FullWorthSpaceId` (CASCADE), `UserId` (RESTRICT), `BaseUrl`, `ApiTokenProtected` (encrypted), `DefaultQuery`, `IsEnabled`, `LastSyncAt` | `M/20260901211500_BulkReceiptImports.cs:60-73`. Name says "Receipt" but it is shared with payslips and contracts (section 4). |
| `PaperlessImportPresets` | Saved query, manual or automatic | `UserId`, `Name` (UNIQUE per space+user, case-insensitive), `Query`, `EditorJson`, `AutoImport`, `AnalyzeAutomatically`, `Currency`, `Kind` (`receipt`, `payslip`, `contract`), `LastSeenDocumentId`, `LastCheckedAt`, `LastImportedAt`, `LastError` | CHECK `Currency ~ '^[A-Z]{3}$'` (`M/20260906213000_PaperlessImportPresets.cs:16-39`); kind and per-user name `M/20261110100500_PaperlessPresetKind.cs`; kinds `src/FullWorth.Backend/Modules/Paperless/PaperlessModels.cs:33-38`. |
| `PaperlessUploads` | FullWorth stored this purchase's file in Paperless | `PurchaseId` (UNIQUE, CASCADE), `Checksum` (MD5, UNIQUE per space), `TaskId`, `UploadedByUserId` | `M/20261105120000_AddPaperlessUploads.cs:14-35`. MD5 is the only way to recognise our own document on a later import. |
| `AmazonConnections` | Encrypted browser session per user and space | `UserId`, `Marketplace` (default German marketplace), `EncryptedStorageState`, `Status` (`connected`, `requires_reauth`...), `LastSyncAt`, `LastSuccessfulSyncAt`, `LastError` | `M/20260830150000_AddAmazonOrderSync.cs:16-36`; product decision for server-side browser automation `docs/PRODUCT_DECISIONS.md:142-160`. |
| `AmazonOrderMetadata` | Order status and non-bank payment part | PK `PurchaseId` (CASCADE), `ExternalStatus`, `NonBankPaymentAmount`, `NonBankPaymentSource` (default `amazon`) | same migration :39-52. Covers gift card / balance parts that never hit the bank. |

---

## 2. Special cases and rules in code

### 2.1 Amounts and rounding
- Money rounds per currency: 0 decimals for 16 currencies (JPY, KRW...), 3 for 7 (KWD, BHD...),
  else 2; midpoint away from zero (`P/PurchaseArticleCalculator.cs:41-52`).
- Tolerance = half a minor unit: 0.5 / 0.0005 / 0.005 (`:54-58`). The DB guard copies the same
  table by hand (`M/20260830214500_PurchasePaymentAllocationIntegrity.cs:70-82`).
- Reconcile formula: `merchandise - basket discounts + deposit + tip/shipping/fee + rounding`
  must equal `|TotalAmount|` (`P/PurchaseArticleCalculator.cs:139-241`). Item discounts are already
  in `TotalPrice` and are NOT subtracted again. Tax is informational only.
- Tip/shipping/fee header amounts count only if no line of that type exists (`:195-198`).
- If `SubtotalAmount` is set, a second "receipt formula" check must also pass (`:215-225`).
- `RoundingAmount` is signed; `TotalAmount` must be >= 0 (`P/PurchaseLifecycleService.cs:301`).
  A pure return receipt (negative total) cannot be stored as a purchase.
- Amazon uses a fixed 0.01 tolerance, not the currency table (`P/Amazon/AmazonPurchaseFinancials.cs:46-47`).
- OCR repair: if exactly one price changed in one look-alike digit makes the receipt add up, it is
  fixed and the receipt is flagged never-auto-confirm (`P/Extraction/ReceiptBlock.cs:55-75`).

### 2.2 Quantities, pack sizes, unit prices
- Units normalize: Stueck/stk/pcs -> `piece`, liter -> `l`, washload -> `load`... (`P/PurchaseArticleCalculator.cs:264-279`).
- `cl` is converted to `ml` (`P/PackSize.cs:103-104`).
- Pack size is read from the quantity text first, then from the END of the name ("Knoblauch 200 g",
  "Eier, 10er", "5x55g"), or a leading "6er". Name keeps its rest; `RawName` keeps the original
  (`P/PackSize.cs:37-76`). A user-set pack always wins (:44). "Super 95" or "3,5 %" are not packs.
- `1,250 kg` is read as 1.25 (three-digit tail = decimal for prices) (`P/PackSize.cs:98-99`).
- Base price: kg/l/m quantity -> unit price is already base; g/ml -> x1000; else unit price /
  (pack size x count) (`P/PurchaseArticleCalculator.cs:70-94`). Base price is recomputed when the pack
  changes, else the stored one is dropped (`P/PurchaseAuthorizationStore.cs:612-620`).
- Unit price is derived as `TotalPrice / Quantity` when missing (`:616`).
- Existing rows got packs back-filled once by SQL with the same rules, but the base price there is
  rounded to 2 decimals for every currency (`M/20261111210000_PurchaseItemPackBackfill.cs:22-77`).
- Shrinkflation flag: smaller pack AND higher base price (`P/PurchaseArticleCalculator.cs:243-262`).

### 2.3 Discounts and deposit (Pfand)
- `PurchaseDiscounts` is the truth; `Purchases.DiscountAmount` and item discount fields are mirrors
  rebuilt on every write (`P/PurchaseDiscountService.cs:36-40, 206-219`).
- Summary edit may not change the discount if canonical rows exist; an old client's single discount
  number becomes one basket row "Manual discount" (`P/PurchaseLifecycleService.cs:76-99`).
- Re-import replaces only rows of the same source; manual rows survive; identical re-import is a
  no-op (`P/PurchaseDiscountService.cs:130-134`).
- Legacy negative `discount`/`coupon` item lines count only while no canonical discount exists
  (`P/PurchaseArticleCalculator.cs:172-177`, `P/PurchaseAllocationBuilder.cs:55-62, 86-92`).
- Amazon never overwrites a confirmed order or manual discounts; no discount on the page is not
  proof that it vanished (`P/Amazon/AmazonPurchaseFinancials.cs:27-37`).
- Deposit is separate from merchandise; it gets its own allocation without category
  (`P/PurchaseAllocationBuilder.cs:64-78, 94-96`).
- Deposit RETURN (Leergut, negative Pfand line) is stored as a basket discount of type `other`
  labeled "Pfandrückgabe" (`P/Extraction/ReceiptBlock.cs:118-122`). So discount analytics may count
  bottle returns as savings, while the AI prompt treats it as "not a discount".
- The grocery categorizer ignores Leergut/Pfand lines (`P/GroceryItemCategorizer.cs:57-58`).

### 2.4 Returns and refunds
- Item return: quantity > 0 and the sum of returns <= bought quantity; amount >= 0; refund booking
  must be in an account the user owns (`P/PurchaseWorkspaceService.cs:630-635`).
- With a refund booking, Belege WRITES finance fields on that booking: `RefundOfTransactionId` = first
  linked payment, `RefundCategoryId` = item category (`P/PurchaseWorkspaceService.cs:638-644`).
- Product decision: a refund reverses the expense, it is not income (`docs/PRODUCT_DECISIONS.md:93`).
- Amazon refunds are their own table; "already used" refund bookings are read over ALL spaces
  (`P/Amazon/AmazonSqlStore.cs:185-189`), filtered later by the caller.

### 2.5 Duplicates
- Same file: SHA-256 per space blocks a second upload (`P/PurchaseCaptureService.cs:68-75`,
  `P/PurchaseDocumentService.cs:62-73` with `force`, `P/ReceiptScanQueueService.cs:565-575`).
  The capture path does NOT apply the visibility filter, the other two do.
- Same receipt, other photo: warning only, never merge. Match = same date, currency, total within
  tolerance, similar merchant, then same receipt number OR >= 80 % of item names (min 2)
  (`P/PurchaseSemanticDuplicateDetector.cs:8-97`).
- Imports: per-batch `ExternalKey`, `ContentFingerprint`, a Paperless doc that FullWorth uploaded itself
  (MD5) is skipped (`P/ReceiptImports/ReceiptImportService.cs:225-241, 360`).
- Amazon orders: UNIQUE (space, `Source`, `ExternalOrderId`) (`Data/FullWorthDbContext.cs:479`).
- Multi-page scans: overlapping items of two pages are merged (`P/ReceiptScanQueueProcessor.cs:740-752`).

### 2.6 Review, confirm and auto-confirm
- DB triggers set `confirmed` back to `review`/`needs_review` and delete accepted differences on ANY
  item change in 22 columns (incl. `ProductId`, `CategoryId`, `Name`) and on any payment-link change
  (`M/20260830213000_PurchaseReviewAndPaymentCurrencyIntegrity.cs:16-110`).
- Confirm checks: merchant + currency; no foreign-currency payment; each booking exists, is an
  expense, not over-allocated; item difference, receipt formula, payment difference reconciled or
  accepted (`P/PurchaseLifecycleService.cs:126-200`). Unlinked/cash purchases allowed by default (:42).
- Confirm with exactly one payment, same currency, same amount, not a transfer: replaces only its own
  splits on the booking; refuses if manual/foreign splits exist; result must balance
  (`P/PurchaseLifecycleService.cs:202-242`).
- Auto-confirm is OFF by default (`P/ReceiptImports/ReceiptImportModels.cs:46-53`). AI result: no
  warnings, merchant, date, total > 0, items, receipt confidence >= 0.8, each line >= 0.7. Local PDF
  text: confidence >= 0.85 (`P/ReceiptAutoConfirmService.cs:25-62`, `P/Extraction/ReceiptTextParser.cs:24`).
  Then the normal confirm runs WITHOUT touching bookings, and a note is appended
  (`P/PurchaseLifecycleService.cs:253-274`). Logs carry only a reason code, never content.
- Only confirmed purchases count in analytics, product prices and the price index
  (`P/PurchaseInsightStore.cs:35`, `P/ProductService.cs:93-96`).

### 2.7 Item categories
- Item rules: finance `CategorizationRules` with `Target = item`, by priority, match on name, brand,
  sku, asin, barcode or raw name, with amount range; manual lines skipped
  (`P/PurchaseAuthorizationStore.cs:537-567`).
- Any write that brings a `CategoryId` marks the line `manual` (`P/PurchaseAuthorizationStore.cs:646`),
  also when a system sent the category. Learning reads only `manual` lines (`P/ProductLearningStore.cs:29-38`).
- Known names: system-read lines get name + product from a merchant-less alias (`P/ProductService.cs:208-229`).
- Grocery refinement moves lines from `food.groceries`/none to sub-keys by word lists, order = logic
  (`P/GroceryItemCategorizer.cs:5-62`, applied `P/PurchaseAuthorizationStore.cs:222-250`).
- Categories are finance-owned keys (`food.groceries.dairy`, `shopping.household`...).

### 2.8 Price index
- Chained quarter to quarter; item key = first word of merchant + product id or normalized name +
  pack; median unit price per quarter; weight = earlier quarter spend; ratio outside 0.4..2.5
  dropped; >= 3 matched items or no point; gap <= 4 quarters (`P/PriceIndexCalculator.cs:11-108`).
- Uses `OriginalUnitPrice` if present, else unit price (`P/PurchaseAdvancedInsights.cs:173-178`), so
  discounts do not lower the index.

### 2.9 Multi-currency
- Booking currency is copied into the payment link by trigger, never from OCR or client
  (`M/20260830214500_PurchasePaymentAllocationIntegrity.cs:66-68`).
- A foreign-currency payment blocks confirm; no FX conversion exists for that case (`P/PurchaseLifecycleService.cs:157-164`).
- Analytics convert to the space base currency with finance FX at the purchase date and report
  `incompleteFx` (`P/PurchaseAnalyticsService.cs:58`, `P/PurchaseAdvancedInsights.cs:75-98`).
- The price index skips other currencies instead of converting (`P/PurchaseAdvancedInsights.cs:170-172`).
- Product history compares only same-currency neighbours (`P/ProductService.cs:362`).

### 2.10 Delete and rollback
- Delete purchase: generated splits keep the money but lose `PurchaseItemId`; children cascade;
  stored files are deleted after the commit (`P/PurchaseWorkspaceService.cs:302-319`).
- Rollback of an import run deletes only purchases nobody worked on: no payment link, allocation,
  return, split, accepted difference, refund or spending review (`P/PurchaseImportProvenance.cs:25-60`).
  A test checks this list against the live schema.
- Replace items: generated splits are deleted, manual splits only lose the item pointer
  (`P/PurchaseAuthorizationStore.cs:292-310`).
- Product delete does not exist; archive and merge only (`P/ProductService.cs:231-240, 433-466`).
- Space purge deletes all receipt files, incl. legacy paths (`src/FullWorth.Backend/Modules/DataErasure/AccountPurgeService.cs:331-343`).
- Paperless upload row cascades away, so after a rollback the same Paperless document can be imported again (by design).

---

## 3. Rules to carry over (one per real defect)

| # | Rule | Defect it comes from |
|---|---|---|
| R1 | Parse numbers by their separators, never by culture; for prices "1,250" is 1.25. | P0-1: dot-decimal amounts imported 100x too large (`docs/IMPROVEMENT_PLAN.md:57-75`); PackSize uses the same parser (`P/PackSize.cs:99`). |
| R2 | One payment model (N:M with share). No second link table. | Amazon built `PurchaseTransactionLinks` in parallel (`M/20260830151000_UnifyPurchasePaymentLinks.cs` header). |
| R3 | One product model. No DB triggers that silently link items. | Two product systems in parallel (`M/20260831140000_UnifyLegacyPurchaseProductSchema.cs` header). |
| R4 | One way to accept a difference, bound to the amount. | Second unused confirmation table (#177). |
| R5 | One reconciliation calculation for every screen. | Purchase page read the old `TransactionId` and showed "ok" while the workshop showed a difference (`P/PurchaseReconciliationView.cs:3-12`). |
| R6 | Never let the sum of shares exceed the booking; lock the booking row while checking. | Old Amazon links allocated one charge to many purchases; race on concurrent writes (`M/20260830213000...:146-150`, `M/20260830214500...:34-41`). |
| R7 | DB tolerance and app tolerance must be the same table. | Guard raised 23514 on valid splits (`M/20260830214500...:70-73`). |
| R8 | Record which run created which purchase; roll back only untouched ones. | No way to undo one import or Amazon sync (#141, `P/PurchaseImportProvenance.cs:12-22`). |
| R9 | Read the file paths BEFORE the cascade deletes the document rows. | Files stayed on disk after delete (#141, `P/PurchaseWorkspaceService.cs:312-314`). |
| R10 | Barcode uniqueness must be per space, and checks must not reveal other spaces. | `ProductBarcodes.Code` is globally unique and the add-check is not space-filtered (`P/ProductService.cs:275-276`). Found in code, not in the plan. |
| R11 | A system-made category is not "manual". | Any write with a category sets `manual` (`P/PurchaseAuthorizationStore.cs:646`); learning would learn from its own guesses. Found in code. |
| R12 | Housekeeping changes (product rename/merge, category merge, grocery refine) must not un-confirm receipts. | The item trigger reacts to `Name`, `ProductId`, `CategoryId`; rename (`P/ProductService.cs:204-205`), merge (:443-444), refine (`P/PurchaseAuthorizationStore.cs:244`) and finance category merge (`src/FullWorth.Backend/Modules/Categories/CategoryMergeStore.cs:136`) all hit it. Follows from code; tests seed `needs_review`, so they would not see it. |
| R13 | A deposit return is not a discount. | Parser stores Leergut as discount (`P/Extraction/ReceiptBlock.cs:118-122`). |
| R14 | Same visibility rule in every duplicate check. | Capture path SHA check ignores private/account visibility (`P/PurchaseCaptureService.cs:69-70`). |
| R15 | Tenant scoping must be structural (filter or interceptor), not remembered per query. | P2 "Tenant isolation has no enforcing layer", 51 entities, 0 filters (`docs/IMPROVEMENT_PLAN.md:886-912`). |
| R16 | One config name per secret; say which key is used. | Receipt scanning silently off when only the new Codex key was set (`docs/IMPROVEMENT_PLAN.md:957-966`). |
| R17 | Preset names unique per user, not per space. | Two members with the same preset name got a 500 (`M/20261110100500_PaperlessPresetKind.cs` comment). |
| R18 | Analytics and prices only from confirmed receipts. | Unreviewed OCR became "latest price" (`P/ProductService.cs:93-96`). |
| R19 | Keep the pack out of the name, keep the raw name. | Pack was never comparable because it sat in name/quantity (`M/20261111210000_PurchaseItemPackBackfill.cs:9-17`). |
| R20 | Validate file magic bytes, not only the extension. | P1.3 mislabeled uploads (`P/ReceiptSignature.cs:3-6`). |
| R21 | Never log receipt content; only reason codes. | `P/ReceiptAutoConfirmService.cs:18`. |
| R22 | Retain OCR full text only for a limited time. | #142 (`src/FullWorth.Backend/Modules/Import/ImportStagingCleanupService.cs:111-129`). |

---

## 4. Links into finance and other areas

Finance 6.1 already lists: `Purchases.TransactionId`, `PurchasePaymentLinks`, refunds, `TransactionAllocations.PurchaseItemId`,
`FinanceTags`, `Categories`, `Merchants`, transaction merge, notifications, purge, import jobs. Added or sharpened here:

| Link | Direction (who holds the key) | Detail | Capability? |
|---|---|---|---|
| Payment share | Belege -> booking (`PurchasePaymentLinks.TransactionId`) | DB trigger reads `Transactions` + `Accounts` for amount, currency, space, and locks the row | YES: "get booking (amount, currency, owner)", "reserve share" |
| Article split | Belege WRITES finance `TransactionAllocations` (+ own `PurchaseAllocationLinks`) | confirm, discount edit, item replace, delete all create/delete finance split rows (`P/PurchaseAllocationBuilder.cs`, `P/PurchaseDiscountService.cs:229-240`) | YES: "replace splits owned by receipt X" |
| Refund link | Belege WRITES `Transactions.RefundOfTransactionId`, `RefundCategoryId` | `P/PurchaseWorkspaceService.cs:638-644` | YES: "mark booking as refund of" |
| Visibility | Belege reads finance `AccountOwners` | read = any linked account, write = owner of all (`P/PurchaseLifecycleService.cs:285-294`) | YES: "can user see/own booking" |
| Item categories | Belege -> finance `Categories` (`PurchaseItems.CategoryId`, `Products.DefaultCategoryId`) | finance category merge writes `PurchaseItems.CategoryId` directly (`.../Categories/CategoryMergeStore.cs:136`) | YES: category catalogue + "category merged" event |
| Item rules | Belege reads finance `CategorizationRules` (`Target = item`) | `P/PurchaseAuthorizationStore.cs:539-541` | YES, or move item rules to Belege |
| Merchants | Belege -> `Merchants` (`Purchases.MerchantId`, `ProductAliases.MerchantId`) | normalization via finance `MerchantNormalization` (`P/PurchaseMerchantService.cs:17-28`) | YES: shared merchant directory |
| Collections | shared row `FinanceTags` | `PurchaseTagLinks` vs `TransactionTags`, `BudgetTags` | Owner to decide (finance open question 2) |
| FX | Belege uses finance `CurrencyConverter` | analytics only | YES: "rate at date" |
| Space base currency | Belege reads `FullWorthSpaces.BaseCurrency` | `P/PurchaseDiscountAnalytics.cs:76-80` | YES (space/profile) |
| Bank connection delete | finance nulls `Purchases.TransactionId` | `src/FullWorth.Backend/Modules/BankConnections/BankConnectionStore.cs:149-150`; no handling of `PurchasePaymentLinks` (FK RESTRICT) found there, so a linked booking may block the delete (not run) | event "bookings deleted" |
| Pending cleanup | finance reads Purchases | a pending booking with a linked purchase is kept (`.../Ingestion/IngestionService.cs:379-381`) | YES: "is booking referenced" |
| Refund scoring | finance reads Purchases (`ExternalOrderId`, merchant) | `.../Transactions/RefundCandidateStore.cs:39-44` | YES: "purchase for booking" |
| Expense analytics | finance reads confirmed Purchases (legacy single link) | `.../Analytics/ExpenseAllocationBuilder.cs:36-42` | YES |
| Transaction detail / bulk | finance reads Purchases, PurchasePaymentLinks, FinanceTags | `.../Transactions/TransactionStore.cs:865-885` | YES |
| Reconciliation report, export | finance reads purchases/tags | `.../Reconciliation/FinancialReconciliationReports.cs:74`, `.../Export/ExportService.cs:28-44` | export per app |
| Notifications | Belege uses finance dispatcher | `purchase_review`, `_scan_failed`, `_unmatched`, `_return_deadline`, `_warranty_deadline` (`.../Notifications/NotificationTypes.cs:17-21`) | YES: notify capability |
| Audit | Belege uses `AuditService` | `P/ProductLearningStore.cs:130` | platform |
| Paperless connection | shared by Belege, Gehalt (payslip) and finance (contract presets) | one row per space (`PaperlessReceiptConnections`), preset `Kind` | YES: shared connector or one per app |
| Tax | Tax reads purchases/items and stores tax documents as purchase documents | `.../Tax/TaxDocumentTargetService.cs:6-26` | YES: "attach document to receipt" |
| Coach | `SpendingReviews.PurchaseId` -> Purchases (SET NULL) | `.../Coach/CoachModelCustomizer.cs:28` | unassigned area |
| Intelligence | price history reads `PurchaseItems` | `.../Intelligence/PriceHistoryStore.cs:31-33` | unassigned area |
| Users / spaces | `CreatedByUserId`, `PaidByUserId`, `ForWhomUserId`, `UserId` on jobs, batches, connections | members via `FullWorthSpaceMembers` | YES: identity |

---

## 5. Sizes

| Item | Number |
|---|---|
| Live purchase-area tables | 27: Purchases, PurchaseItems, Products, ProductAliases, ProductBarcodes, PurchasePaymentLinks, PurchaseAllocationLinks, PurchaseDiscounts, PurchaseDocuments, PurchaseExtractionRuns, PurchaseDifferenceAcceptances, PurchaseItemReturns, PurchaseRefunds, PurchaseTagLinks, FinanceTags (shared), ReceiptScanJobs, ReceiptScanSources, ReceiptScanItemSources, ReceiptImportBatches, ReceiptImportItems, PurchaseImportLinks, PaperlessReceiptConnections, PaperlessImportPresets, PaperlessUploads, AmazonConnections, AmazonOrderMetadata, AmazonSyncRuns |
| Dropped purchase tables | 8: PurchaseTransactionLinks, PurchaseReconciliationConfirmations, ProductIdentities, ProductIdentityAliases, PurchaseItemProductLinks, 3 x LegacyMain* |
| EF entities vs raw SQL | 14 EF DbSets (`Data/FullWorthDbContext.cs:57-68` + discounts/allocation links); 13 raw SQL tables |
| DB triggers | 5 (review on items, review on payments, payment currency, allocation guard, receipt path mirror) |
| Migrations | 129 in `Migrations/`; about 30 create or change purchase tables, 62 mention one; 2 are empty compatibility markers |
| Backend C# `Modules/Purchases` | 81 files, about 16 800 lines (largest: scan queue processor 1 042, receipt import service 872, workspace service 811) |
| Paperless module | about 1 300 lines |
| Web (pages, JS, CSS for purchases/receipts) | about 8 750 lines |
| Tests `Purchases` + `Paperless` | 58 files, about 9 800 lines |
| HTTP routes | about 143 purchase/product/receipt/Amazon/Paperless routes in `tests/FullWorth.Backend.Tests/Architecture/route-surface.txt` |

---

## 6. Open questions for the design

1. One state field or two? `Status` (captured/review/confirmed) and `ReviewState` overlap.
2. Should housekeeping (rename, merge, category refine) re-open confirmed receipts (R12)? If not,
   which fields really change the money and must re-open?
3. Belege writes finance split rows and refund fields today. In two apps: does Belege ask finance
   to "replace my splits", or does finance pull the item breakdown?
4. Receipt visibility follows finance account ownership. Keep that, or give receipts their own
   sharing (space / private / shared with person)?
5. Who owns collections (`FinanceTags`)? Same question as finance open question 2.
6. Item categories: use the finance category tree through a capability, or own a product category
   tree in Belege (grocery keys) and map to finance categories?
7. Item rules: stay in finance `CategorizationRules` or move into Belege?
8. Foreign-currency payment for a receipt: support a stated rate, or keep blocking confirm?
9. Deposit return: own line type / field instead of a discount (R13)?
10. Negative receipts (pure returns, credit notes): allow `TotalAmount < 0` or model as returns only?
11. Products: per space; barcode unique per space (R10). Use the knowledge-pack GTIN catalogue or not?
12. Paperless connection is shared by three areas. One connector service, or one connection per app?
13. Amazon: keep server-side browser automation (product decision) in the new app?
14. Keep DB triggers for integrity (review reset, allocation guard), or move the rules into the
    store layer? The conventions say constraints validate, they do not run workflows
    (`docs/DATABASE_CONVENTIONS.md:13`), which the review-reset trigger does.
15. Identifiers: conventions want BIGINT identity for new tables (`docs/DATABASE_CONVENTIONS.md:15`); FullWorth uses uuid everywhere. Which for Belege, given links into finance?
16. Legacy fields to drop on migration: `Purchases.TransactionId`, `ReceiptImagePath`, legacy
    discount item lines, `PerceptualHash` (never written), `PurchaseTransactionLink` class.
17. Coach spending reviews, Tax documents and Intelligence price history point at receipts but
    belong to no planned app. Where do they go?
