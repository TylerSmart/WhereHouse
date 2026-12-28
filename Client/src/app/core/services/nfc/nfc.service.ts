import { Service, computed } from '@angular/core';

interface NdefWriterLike {
  write: (message: { records: { recordType: string; data: string }[] }) => Promise<void>;
}

interface WindowWithNdef extends Window {
  NDEFReader?: new () => NdefWriterLike;
}

/** Web NFC tag writer and shareable scan deep-link helper. */
@Service()
export class NfcService {
  readonly isSupported = computed(
    () =>
      typeof window !== 'undefined' && typeof (window as WindowWithNdef).NDEFReader === 'function',
  );

  getDeepLinkUrl(shortCodeOrToken: string): string {
    const origin = typeof window !== 'undefined' ? window.location.origin : '';
    return `${origin}/scan/${encodeURIComponent(shortCodeOrToken.trim())}`;
  }

  async writeUrlTag(url: string): Promise<void> {
    const ReaderCtor =
      typeof window !== 'undefined' ? (window as WindowWithNdef).NDEFReader : undefined;
    if (!ReaderCtor) {
      throw new Error('Web NFC is not supported on this device/browser.');
    }

    const writer = new ReaderCtor();
    await writer.write({
      records: [{ recordType: 'url', data: url }],
    });
  }

  async copyDeepLink(shortCodeOrToken: string): Promise<boolean> {
    const url = this.getDeepLinkUrl(shortCodeOrToken);
    if (typeof navigator !== 'undefined' && navigator.clipboard?.writeText) {
      await navigator.clipboard.writeText(url);
      return true;
    }
    return false;
  }
}
