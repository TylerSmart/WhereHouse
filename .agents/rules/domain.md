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
  - Authenticated by `PersonalAccessTokenAuthenticationHandler` for `/api/mcp` Streamable HTTP MCP endpoints.

## 2. Core WhereHouse Domain Invariants (`docs/prd.md`)

- **Nested Location Tree (`LocationNode`):**
  - Self-referencing hierarchy (`ParentId`).
  - Nodes are either **Fixed Locations** (Room, Closet, Rack, Shelf) or **Movable Containers** (Bin, Tote, Toolbox).
  - Moving a Movable Container updates only its `ParentId`; all child containers and items inside it automatically inherit the new location path.
- **Four Item Archetypes:**
  1. `Unique` (1-of-1 serialized/distinct assets)
  2. `Quantity` (stackable/consumable items with `CurrentQuantity`, `Unit`, and optional `MinQuantity` low-stock threshold)
  3. `Kit` (composite bundle whose checkout checks out all member items and warns if any child is broken/missing/loaned)
  4. `Nested` (parent item linked to child accessories/parts)
- **Permanent Home vs. Real-Time Status:**
  - Checking an item out (`InUse` or `LoanedOut`) **must never overwrite** its `HomeLocationId`.
  - Lifecycle states: `InPlace`, `InUse`, `LoanedOut`, `StagedToSell`, `StagedToDonate`, `Archived` (`Sold`, `Donated`, `Recycled`, `BrokenTrashed`, `Consumed`).
- **"Secret / Gift Mode" Privacy (`IsPrivate`):**
  - Items or Containers marked `IsPrivate = true` are strictly visible **only** to their `OwnerId` (and explicitly shared users).
  - Every query (search, bin contents, item counts, QR scan, dashboard widgets) **must** filter out private records when queried by other household users.
- **Notifications (`Ntfy`, `SlackWebhook`, `Pushover`, `SmtpEmail`, `DiscordWebhook`, & PWA Web Push):**
  - Shared household notification channels must use non-private (`userId: null`) overviews so private items never leak.
  - PWA Web Push digests and scheduled alerts via `IPushNotificationService` are strictly scoped per `userId` via `SendToUserAsync` using that user's own `GetOverviewInternalAsync(userId, ...)`.
