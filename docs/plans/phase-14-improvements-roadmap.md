# Phase 14 — Comprehensive Improvement Roadmap

> **Tracking Document:** Tracks implementation and verification progress for all 14 enhancements across 6 execution waves.

---

## Wave 1: Privacy Consistency, Search Performance & Intelligence, Real PDF Extraction & Full-Fidelity Backup ZIP (Items #13, #14)

- [x] **1.1 Centralized `SharedWithUserIds` Access Helper (`Data/Services/ItemAccessHelper.cs`)**
  - [x] Safe `Guid[]` JSON parsing (`IsSharedWithUser`) + `IsLocationAccessible` + `IsItemAccessible`
  - [x] Wire across `ItemService`, `SearchService`, `AttachmentService`, `ScanService`, `BarcodeLookupService`, `InsuranceExportService`, `ActionCenterService` (preserving `userId == null` private exclusion!), `CheckoutService`, `LifecycleService`, `MaintenanceService`, `DataPortabilityService`
- [x] **1.2 Real `ToUnicode` CMap PDF Text Extraction (`Core/Attachments/PdfTextExtractor.cs`)**
  - [x] Add `PdfPig` (`UglyToad.PdfPig`) package to `Core/App.Core.csproj`
  - [x] Primary extraction via `PdfDocument.Open` with fallback to bounded raw stream scanner
  - [x] Unit tests in `Tests/Core.UnitTests/PdfTextExtractorTests.cs`
- [x] **1.3 SQL-Pushed Search & Item Queries + Fuzzy Matching & Hardware Synonym Engine (`Core/Search/SearchQueryMatcher.cs`)**
  - [x] Bidirectional hardware/household synonym map + bounded Damerau-Levenshtein fuzzy matcher + relevance scoring
  - [x] Eliminate N+1 location count queries and eager 32 KB `ExtractedText` loads in `SearchService` and `ItemService`
  - [x] Unit tests in `Tests/Core.UnitTests/SearchQueryMatcherTests.cs`
- [x] **1.4 Full-Fidelity Round-Trip Backup & Restore ZIP (`DataPortabilityService` + `PortabilityController` + Vault UI)**
  - [x] Extend `WhereHouseExportBundleDto` (v2.0 backward-compatible with v1.0) with QR codes, loadouts, maintenance schedules, attachments, location cover photos, declutter/graveyard, map pins, dismissal dates
  - [x] `GET /api/portability/export/zip` & `POST /api/portability/import/zip` with Zip-Slip path validation & dry-run preview
  - [x] Vault UI Full Backup ZIP export & import support
- [x] **Wave 1 Verification:** Solution build + Core UnitTests + API IntegrationTests + Angular lint & unit tests

---

## Wave 2: WebP Thumbnails, Item Photos Everywhere & Read-First Item Detail Drawer (Items #5, #6)

- [x] **2.1 Server-Side WebP Thumbnails & EF Core Schema Migration**
  - [x] Add `SixLabors.ImageSharp` (`2.1.13`) to `Infrastructure/App.Infrastructure.csproj`
  - [x] `IImageProcessingService` / `ImageProcessingService` (AutoOrient + resize max 400px + WebP quality 80, graceful `null` on invalid/synthetic bytes)
  - [x] EF entities & migration `AddPhase14ThumbnailsPinsDismissalsAndBarcodeCache` (Attachment thumbnails, Location cover thumbnails + MapPinX/Y, Item coverage dismissal timestamps, `CachedBarcodeProduct`)
  - [x] Update `AttachmentService`, `LocationService`, `AttachmentsController` (`?inline=true`, `?thumbnail=true`, `Cache-Control`, `nosniff` allowlist), `LocationsController` (`?thumbnail=true`)
- [x] **2.2 Render Item Primary Photos Across Frontend**
  - [x] `DashboardComponent` item grid cards & table rows (via `<app-auth-image>` + `AuthMediaService`)
  - [x] `ScannerDialogComponent` X-Ray list & Item view
  - [x] `SmartSearchDialogComponent` active item results
  - [x] `LoadoutsWorkspaceComponent` & `DeclutterWorkspaceComponent`
- [x] **2.3 Read-First Item Detail Inspector Drawer (`features/dashboard/item-detail-drawer/`)**
  - [x] Right slide-over drawer (full-screen sheet on mobile) with photo gallery, location breadcrumb, 1-tap Grab/Loan/Return/Qty, cart/print/NFC/Edit actions, inline attachment/PDF preview, and unified checkout + maintenance timeline
  - [x] Wire click on item title/row in Dashboard, Smart Search, and Upkeep to Inspector Drawer; update impacted E2E tests
- [x] **Wave 2 Verification:** Build + Core/Infrastructure UnitTests + API IntegrationTests + Angular lint & unit tests

---

## Wave 3: Spatial Explorer Superpowers, Visual 2D Photo Pinboard Map, SearchableSelect Adoption & Upkeep Polish (Items #7, #8, #9)

- [x] **3.1 Subtree Rollup, Scoped Filtering, Recursive Counts & Item Drag-and-Drop**
  - [x] `TotalSubtreeItemCount`, `MapPinX`, `MapPinY` on `LocationNodeDto` / `LocationTreeNodeDto`
  - [x] "Include sub-locations" toggle chip + scoped "Filter this view" + tree quick-filter & Expand/Collapse All + item-to-tree HTML5 drag-and-drop with Undo snackbar + clean CTA button hierarchy
- [x] **3.2 Visual 2D Room / Rack Photo Pinboard Map (`features/dashboard/location-map-view/`)**
  - [x] `PATCH /api/locations/{id:guid}/pin` endpoint & service validation
  - [x] Interactive pinboard canvas with Edit Pins mode, drag/click placement, view navigation, and highlight pulse
- [x] **3.3 `SearchableSelectComponent` Adoption & Upkeep Workspace Upgrades**
  - [x] Wire `app-searchable-select` across ItemDialog, RapidIntake, Scanner, MoveLocation, LabelStudio, Loadouts, ActionCenter, Vault, SmartSearch (plus impacted E2E locators)
  - [x] Deduplicate Upkeep filter pills (unified KPI filter bar)
  - [x] Low Stock `+1 / +5 / +10 / Set Qty` + Shopping List modal (grouped by Retailer, Copy Markdown/Text, Download CSV)
  - [x] `POST /api/action-center/coverages/{itemId:guid}/dismiss` + View Item / Dismiss buttons on Expiring Coverage cards (cleared if item dates are edited)
- [x] **Wave 3 Verification:** Build + UnitTests + API IntegrationTests + Angular lint & unit tests

---

## Wave 4: Universal Camera Scanner, Live Retail Barcode Lookup, AI Vision Intake & NFC (Items #1, #2, #3, #4)

- [x] **4.1 Universal Camera Scanner + Rapid Intake/Audit Camera + Blank QR Create-and-Bind**
  - [x] Install `@zxing/browser` & `@zxing/library` in `Client/`
  - [x] Reusable `CameraBarcodeScannerComponent` (native `BarcodeDetector` + ZXing fallback, single & continuous modes, haptic feedback)
  - [x] Integrate into `ScannerDialog` (Tab 1 + Tab 2 Destination & Continuous Audit), `RapidIntakeDialog` (Barcode, QR token, inline camera photo capture), and `ItemDialog`
  - [x] Blank QR inline "Create New & Bind" workflow in `ScannerDialog`
- [x] **4.2 Live Retail Barcode Lookup + `CachedBarcodeProducts` + Thumbnail Auto-Import**
  - [x] `IExternalBarcodeProvider` / `ExternalBarcodeProvider` (OpenLibrary ISBN, OpenProductsFacts, OpenFoodFacts, UPCitemdb)
  - [x] `BarcodeLookupService` household → DB cache → curated → external cascade + SSRF-safe `ImportThumbnailUrl` attach in `RapidIntakeService`
- [x] **4.3 AI "Dump-a-Bin" Vision Intake & Receipt/Serial-Plate Parser**
  - [x] `IVisionIntakeService` / `VisionIntakeService` (OpenAI-compatible / Ollama, Gemini, Mock) + `IntakeController` vision endpoints
  - [x] Rapid Intake "AI Photo Scan" tab (Bin & Receipt modes, editable batch review table, config hint when disabled) + ItemDialog "Scan Receipt / Nameplate" button
- [x] **4.4 NFC Tag Writing & Deep-Link Helper**
  - [x] `NfcService` (`NDEFReader` Web NFC + clipboard deep-link helper) wired into Label Studio, Dashboard Selected Node Banner, and Item Detail Drawer
- [x] **Wave 4 Verification:** Build + UnitTests + API IntegrationTests + Angular lint & unit tests + prod build + E2E RapidIntake locator sync

---

## Wave 5: Full-Power MCP Server Expansion & Home Assistant / Structured Event Webhooks (Items #10, #11)

- [x] **5.1 Expanded MCP Server Tool Suite (`API/Mcp/WhereHouseMcpTools.cs`)**
  - [x] Full 24-tool suite covering locations, categories, items, quantity adjust, batch intake, rich search, checkouts/returns, loadouts, upkeep/maintenance, attachment text reading, and declutter/graveyard lifecycle
  - [x] Expanded integration tests in `McpServerIntegrationTests.cs` (explicit ToolAnnotations + execution + strict privacy isolation)
- [x] **5.2 Home Assistant REST Sensor Endpoint & Structured `GenericWebhook` Events**
  - [x] `NotificationChannelType.GenericWebhook` with HMAC-SHA256 `X-WhereHouse-Signature` & opt-in `Notifications:AllowPrivateNetworkWebhooks`
  - [x] `GET /api/integrations/home-assistant/summary` (`HomeAssistantSummaryDto`) supporting JWT & PAT (`IntegrationsController`)
  - [x] Real-time event webhook dispatch via `IWebhookEventService` on low-stock, checkout/return, and maintenance completion (privacy-safe for shared channels)
  - [x] `ExternalChannelsPanel` UI support + ready-to-copy Home Assistant `configuration.yaml` snippet
- [x] **Wave 5 Verification:** Build + UnitTests + API IntegrationTests + Angular lint & unit tests

---

## Wave 6: True Offline Basement/Shed Mode, Comprehensive E2E Suite & Live Visual QA (Item #12 + Final Audit)

- [x] **6.1 PWA Service Worker Data Caching & IndexedDB Offline Mutation Queue**
  - [x] Update `Client/ngsw-config.json` with `wherehouse-catalog` and `wherehouse-media` rules (remove `/api/todos`)
  - [x] `OfflineQueueService` (IndexedDB + localStorage fallback, auto-replay on reconnect, manual Sync/Clear)
  - [x] Wire into Dashboard, Item Detail Drawer, Scanner, Action Center + `AppShellComponent` offline/pending-sync banner
- [x] **6.2 Full E2E Suite, Formatting, All Tests & Live Visual/Geometry Verification**
  - [x] Add `Tests/Client.E2ETests/Suites/18_Phase14ImprovementsE2ETests.cs` + update any impacted existing E2E suites
  - [x] `dotnet csharpier format .` & `npm run fix`
  - [x] Full build & test runs: `App.slnx`, `Core.UnitTests`, `Infrastructure.UnitTests`, `API.IntegrationTests`, Angular `lint` / `format:check` / `test` / `build:production`, `Client.E2ETests`
  - [x] Live browser visual & geometry audit (1440px desktop & 360px mobile, Light & Dark themes)
  - [x] Update `.agents/rules/domain.md`

---

## Verification Log

- **Wave 2:**
  - `dotnet build App.slnx -c Release`: Passed (0 warnings, 0 errors)
  - `dotnet test --project Tests/Core.UnitTests/App.Core.UnitTests.csproj`: 100 / 100 passed
  - `dotnet test --project Tests/Infrastructure.UnitTests/App.Infrastructure.UnitTests.csproj`: 37 / 37 passed
  - `dotnet test -c Release --project Tests/API.IntegrationTests/App.API.IntegrationTests.csproj`: 152 / 152 passed
  - `Client/`: `npm run lint` passed (0 errors), `npm test -- --watch=false`: 67 files / 355 tests passed
- **Wave 3:**
  - `dotnet build App.slnx -c Release`: Passed (0 errors)
  - `dotnet test --project Tests/Core.UnitTests/App.Core.UnitTests.csproj`: 100 / 100 passed
  - `dotnet test --project Tests/Infrastructure.UnitTests/App.Infrastructure.UnitTests.csproj`: 37 / 37 passed
  - `dotnet test -c Release --project Tests/API.IntegrationTests/App.API.IntegrationTests.csproj`: 155 / 155 passed
  - `Client/`: `npm run lint` passed (0 errors), `npm test -- --watch=false`: 69 files / 357 tests passed
- **Wave 4:**
  - `dotnet build App.slnx -c Release`: Passed (0 warnings, 0 errors)
  - `dotnet test -c Release --no-build --project Tests/Core.UnitTests/App.Core.UnitTests.csproj`: 100 / 100 passed
  - `dotnet test -c Release --no-build --project Tests/Infrastructure.UnitTests/App.Infrastructure.UnitTests.csproj`: 42 / 42 passed
  - `dotnet test -c Release --no-build --project Tests/API.IntegrationTests/App.API.IntegrationTests.csproj`: 157 / 157 passed
  - `Client/`: `npm run lint` passed (0 errors), `npm test -- --watch=false`: 71 files / 361 tests passed, `npm run build:production` passed (0 errors)
- **Wave 5:**
  - `dotnet build App.slnx -c Release`: Passed (0 errors)
  - `dotnet test -c Release --no-build --project Tests/Core.UnitTests/App.Core.UnitTests.csproj`: 100 / 100 passed
  - `dotnet test -c Release --no-build --project Tests/Infrastructure.UnitTests/App.Infrastructure.UnitTests.csproj`: 43 / 43 passed
  - `dotnet test -c Release --no-build --project Tests/API.IntegrationTests/App.API.IntegrationTests.csproj`: 159 / 159 passed
  - `Client/`: `npm run lint` passed (0 errors), `npm test -- --watch=false`: 71 files / 362 tests passed
- **Wave 6 (Final All-Suites Verification):**
  - `dotnet csharpier check .`: Passed (340 files)
  - `Client/`: `npm run lint` passed (0 errors), `npm run format:check` passed (Prettier), `npm test -- --watch=false`: 72 files / 365 tests passed, `npm run build:production`: Passed (0 errors)
  - `dotnet build App.slnx -c Release`: Passed (0 warnings, 0 errors)
  - `dotnet test -c Release --no-build --project Tests/Core.UnitTests/App.Core.UnitTests.csproj`: 100 / 100 passed
  - `dotnet test -c Release --no-build --project Tests/Infrastructure.UnitTests/App.Infrastructure.UnitTests.csproj`: 43 / 43 passed
  - `dotnet test -c Release --no-build --project Tests/API.IntegrationTests/App.API.IntegrationTests.csproj`: 159 / 159 passed
  - `dotnet test -c Release --no-build --project Tests/Client.E2ETests/App.Client.E2ETests.csproj`: 83 / 83 passed (all 18 suites + `VisualGeometry_DesktopAndMobile_LightAndDark_ZeroErrorsOrOverflow`: 0 console errors, 0 page errors, 0 5xx responses, 0 horizontal overflow, 0 non-1:1 icon buttons)
