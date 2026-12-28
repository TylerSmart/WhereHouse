# Domain Rules (`WhereHouse`)

## Core WhereHouse Domain Invariants (`docs/prd.md`)

## 1. Core Identity & Platform Entities (`App.Data.Entities`)

- **`User` (`IAuditable`):**
  - Stores local credentials (`Email`, `NormalizedEmail`, `Username`, `NormalizedUsername`, `PasswordHash`), `IsAdmin` privilege flag (granted automatically to the first registered user), and optional external OIDC identity (`ExternalProvider`, `ExternalSubjectId`).
  - Persists user-level UI preferences in `ThemeSettings` (JSON up to 4000 chars) via `AccountController` (`/api/account/theme`).
- **`UserInvite` (`IAuditable`):**
  - Stores single-use, expiring, SHA-256 hashed invitation tokens (`inv_...` prefix, `TokenPrefix`, `TokenHash`, optional `Email`/`NormalizedEmail`, `ExpiresAt`, `RedeemedAt`, `RedeemedByUserId`, `RevokedAt`) created by Admin users via `/api/account/invites`.
  - Controls account onboarding when `Authentication:Registration:Mode` is `FirstUserOnly` (Production default) or `InviteOnly`.
- **`PersonalAccessToken` (`IAuditable`):**
  - Stores SHA-256 hashed API/MCP tokens (`wh_pat_...` / `pat_...` prefix, `TokenPrefix`, `TokenHash`, `ExpiresAt`, `RevokedAt`, `LastUsedAt`) scoped to `UserId`.
  - Authenticated by `PersonalAccessTokenAuthenticationHandler` (`McpPat` scheme) for `/api/mcp` Streamable HTTP MCP endpoints and `/api/integrations/home-assistant/summary`.

## 2. Core WhereHouse Domain Invariants (`docs/prd.md`)

- **Nested Location Tree & 2D Visual Pinboard (`LocationNode`):**
  - Self-referencing hierarchy (`ParentId`) with precomputed bottom-up `TotalSubtreeItemCount` alongside direct `ItemCount`.
  - Nodes are either **Fixed Locations** (`FixedLocation`: Room, Closet, Rack, Shelf) or **Movable Containers** (`MovableContainer`: Bin, Tote, Toolbox).
  - Moving a Movable Container updates only its `ParentId`; all child containers and items inside it automatically inherit the new location path.
  - Cover photos support normalized `MapPinX`/`MapPinY` (`[0, 1]`) child coordinates via `PATCH /api/locations/{id:guid}/pin` and WebP thumbnails via `?thumbnail=true`/`?inline=true`.
- **Four Item Archetypes:**
  1. `Unique` (1-of-1 serialized/distinct assets)
  2. `Quantity` (stackable/consumable items with `CurrentQuantity`, `Unit`, and optional `MinQuantity` low-stock threshold)
  3. `Kit` (composite bundle whose checkout checks out all member items and warns if any child is broken/missing/loaned)
  4. `Nested` (parent item linked to child accessories/parts)
- **Permanent Home vs. Real-Time Status:**
  - Checking an item out (`InUse` or `LoanedOut`) **must never overwrite** its `HomeLocationId`.
  - Lifecycle states: `InPlace`, `InUse`, `LoanedOut`, `StagedToSell`, `StagedToDonate`, `Archived` (`Sold`, `Donated`, `Recycled`, `BrokenTrashed`, `Consumed`).
- **Centralized Privacy & Explicit Per-Item Sharing (`ItemAccessHelper` & `SharedWithUserIds`):**
  - Items or Containers marked `IsPrivate = true` are strictly visible **only** to their `OwnerId` and explicitly listed `SharedWithUserIds` (provided no ancestor `LocationNode` is private to another user).
  - Centralized in `Data/Services/ItemAccessHelper.cs` across `ItemService`, `SearchService`, `AttachmentService`, `ScanService`, `BarcodeLookupService`, `InsuranceExportService`, `ActionCenterService`, `CheckoutService`, `LifecycleService`, `MaintenanceService`, `DataPortabilityService`, and `HomeAssistantIntegrationService`.
  - Every query (search, bin contents, item counts, QR scan, dashboard widgets, MCP tools, Home Assistant summary) **must** filter out private records when queried by other household users (`userId == null` excludes all private items).
- **Search, PDF Text & Attachments (`PdfTextExtractor`, `SearchQueryMatcher`, `ImageProcessingService`):**
  - PDF attachments extract real text via `PdfPig` (`UglyToad.PdfPig`) with bounded stream fallback for indexed search & MCP `read_item_attachment_text`.
  - Search supports SQL-pushed pre-filtering, bidirectional hardware/household synonyms, and bounded Damerau-Levenshtein fuzzy matching.
  - Image attachments & location cover photos generate server-side `<=400px` WebP thumbnails (`SixLabors.ImageSharp`) served with `X-Content-Type-Options: nosniff` and safe inline MIME allowlists (forcing `attachment` disposition for SVG/HTML).
- **Barcodes, AI Vision & NFC (`BarcodeLookupService`, `ThumbnailImportService`, `VisionIntakeService`, `NfcService`):**
  - Barcode lookup cascades across Household catalog -> 30-day `CachedBarcodeProducts` -> Curated -> External retail providers (`IExternalBarcodeProvider`: OpenLibrary ISBN, OpenProductsFacts, OpenFoodFacts, UPCitemdb); SSRF-safe thumbnail import (`OutboundNetworkGuard`) attaches product photos cleanly.
  - AI Vision intake (`IVisionIntakeService`) supports OpenAI-compatible/Ollama, Gemini, and Disabled/Mock modes for bin photo & receipt/nameplate parsing.
  - Web NFC (`NDEFReader`) and deep-link helpers (`/scan/{shortCode}`) bind physical tags directly to items and bins.
- **Full-Fidelity Backup & Portability (`DataPortabilityService` v2.0):**
  - `/api/portability/export/zip` and `/api/portability/import/zip` perform Zip-Slip-validated round-trip export/import of v2.0 bundles (locations, map pins, cover photos, categories, items, attachments, QR bindings, loadouts, maintenance schedules, and coverage dismissals) with dry-run preview.
- **Upkeep, Dismissals, Notifications & Integrations (`ActionCenterService`, `WebhookEventService`, `HomeAssistantIntegrationService`, `WhereHouseMcpTools`):**
  - Expiring warranty/return alerts support reversible dismissal (`POST /api/action-center/coverages/{itemId:guid}/dismiss`), automatically cleared if item coverage dates change.
  - Supports `Ntfy`, `SlackWebhook`, `Pushover`, `SmtpEmail`, `DiscordWebhook`, `GenericWebhook` (HMAC-SHA256 `X-WhereHouse-Signature` + opt-in `Notifications:AllowPrivateNetworkWebhooks` defaulting `false` via `OutboundNetworkGuard`), & PWA Web Push.
  - Real-time webhook events (`item.low_stock`, `item.checked_out`, `item.returned`, `maintenance.completed`) dispatch via `IWebhookEventService` and **never** send private items (or items inside private locations) to `IsSharedHouseholdChannel` webhooks.
  - `GET /api/integrations/home-assistant/summary` accepts both JWT & PAT (`LocalJwtScheme,McpPatScheme`) scoped strictly to user-accessible inventory; `WhereHouseMcpTools` exposes 24 explicit-annotation MCP tools under `/api/mcp`.
- **PWA Offline Basement/Shed Mode (`ngsw-config.json` & `OfflineQueueService`):**
  - Caches catalog read models (`wherehouse-catalog`) and authorized images (`wherehouse-media`), and queues offline quantity adjustments, returns, and moves in IndexedDB (`localStorage` fallback) for automatic FIFO replay on reconnect.
