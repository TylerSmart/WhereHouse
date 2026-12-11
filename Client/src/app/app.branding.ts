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
