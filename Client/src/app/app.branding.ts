/**
 * Project-specific branding constants.
 *
 * When initializing a new project from this template (or maintaining a downstream fork),
 * keep all frontend brand names, icons, and localStorage prefixes in this file so shared
 * components and services merge cleanly without conflicts.
 */
export const APP_NAME = 'WhereHouse';
export const APP_STORAGE_PREFIX = 'where-house';
export const APP_BRAND_ICON = 'layers';
export const APP_BRAND_MARK_SRC: string | null = 'branding/mark-current-color.svg';
export const APP_BRAND_MARK_LIGHT_SRC: string | null = 'branding/mark-mono-black.svg';
export const APP_BRAND_MARK_BG = '#121418';
export const APP_LOGIN_SUBTITLE = 'Sign in to manage your household & workshop inventory';
export const APP_REGISTER_SUBTITLE =
  'Create an account to organize rooms, storage bins, loadouts, and QR labels';
export const APP_PWA_SUBTITLE = 'Add to your Home Screen for quick, full-screen access';
export const APP_PUSH_DESCRIPTION =
  'Receive privacy-scoped push notifications on this device for your Action Center alerts and scheduled digests.';
export const APP_PWA_SUPPRESS_UPDATE_URL_SEGMENTS: readonly string[] = [];

export const APP_PREVIEW_HEADING = 'WhereHouse Inventory';
export const APP_PREVIEW_CHIP = 'In Place';
export const APP_PREVIEW_BODY =
  'Preview how your Material 3 palette and typography look across rooms, storage bins, loadouts, and QR labels.';
export const APP_PREVIEW_PRIMARY_ICON = 'add';
export const APP_PREVIEW_PRIMARY_LABEL = 'Add Item';
export const APP_PREVIEW_SECONDARY_ICON = 'qr_code_scanner';
export const APP_PREVIEW_SECONDARY_LABEL = 'Scan QR';

export const APP_FONT_SAMPLES: Readonly<
  Record<'roboto' | 'roboto-mono' | 'caveat' | 'share-tech' | 'pacifico', string>
> = {
  roboto: 'Garage > West Rack > Shelf 2 > BIN-014',
  'roboto-mono': 'BIN-042 · ITM-1049 · QTY 24',
  caveat: 'Holiday Storage & Camping Gear',
  'share-tech': 'LOC-005 // SHELF 03 // VERIFIED',
  pacifico: 'Workshop & Household Inventory',
};

export const APP_MCP_DESCRIPTION =
  'Personal access tokens allow external tools and AI agents (such as Antigravity, Claude Desktop, or Open WebUI) to securely search, query, organize locations, track checkouts, and manage WhereHouse inventory via the Model Context Protocol (MCP).';
export const APP_MCP_PLACEHOLDER = 'e.g. Antigravity Inventory Agent';
export const APP_MCP_CAPABILITIES: readonly { readonly icon: string; readonly label: string }[] = [
  { icon: 'account_tree', label: 'Locations & Bins' },
  { icon: 'inventory_2', label: 'Items & Kits' },
  { icon: 'qr_code_2', label: 'QR & Barcodes' },
  { icon: 'backpack', label: 'Loadouts & Loans' },
  { icon: 'notifications_active', label: 'Maintenance & Vault' },
];

export interface AppLegalScope {
  readonly scope: string;
  readonly purpose: string;
}

export interface AppLegalConfig {
  readonly appSummary: string;
  readonly features: readonly string[];
  readonly dataCollected: readonly string[];
  readonly googleApiScopes?: readonly AppLegalScope[];
  readonly thirdPartyServices: readonly string[];
  readonly repositoryUrl: string;
  readonly lastUpdated: string;
}

export const APP_LEGAL: AppLegalConfig = {
  appSummary:
    'Self-hosted household and workshop inventory system for organizing locations, storage bins, QR/barcode labels, kits and loadouts, item checkouts, maintenance alerts, and encrypted vault records.',
  features: [
    'Organize rooms, racks, shelves, storage bins, and itemized household or workshop inventory',
    'Generate printable QR labels, scan barcodes, build packing loadouts, and track item loans',
    'Manage Action Center maintenance reminders, declutter queues, and encrypted vault entries',
    'Query and manage inventory records programmatically through scoped OAuth / personal access tokens and MCP',
  ],
  dataCollected: [
    'Account identity information (username, email address, and external sign-in provider identifier)',
    'Inventory locations, bins, items, photos, barcodes, loadouts, loan logs, vault records, and theme preferences',
    'Optional Web Push subscription endpoints and personal access / OAuth client tokens created in account settings',
  ],
  thirdPartyServices: [
    'Optional OIDC/OAuth identity providers configured by your instance administrator (such as Google or Microsoft)',
    'Google Fonts stylesheets loaded by the web client unless customized or disabled by your deployment',
  ],
  repositoryUrl: 'https://github.com/TylerSmart/WhereHouse',
  lastUpdated: 'December 23, 2026',
};
