import { TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { NfcService } from './nfc.service';

describe('NfcService', () => {
  let service: NfcService;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [NfcService] });
    service = TestBed.inject(NfcService);
  });

  it('generates encoded scan deep links and handles unsupported Web NFC gracefully', async () => {
    const url = service.getDeepLinkUrl('BIN-004');
    expect(url).toContain('/scan/BIN-004');
    expect(service.isSupported()).toBe(false);
    await expect(service.writeUrlTag(url)).rejects.toThrow(/Web NFC/i);
  });

  it('writes NDEF URL record when NDEFReader is available', async () => {
    const writeSpy = vi.fn().mockResolvedValue(undefined);
    class MockNdefReader {
      write = writeSpy;
    }

    const win = window as unknown as { NDEFReader?: unknown };
    const prev = win.NDEFReader;
    win.NDEFReader = MockNdefReader;

    try {
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({ providers: [NfcService] });
      const fresh = TestBed.inject(NfcService);
      expect(fresh.isSupported()).toBe(true);
      await fresh.writeUrlTag('https://wherehouse.local/scan/ITM-001');
      expect(writeSpy).toHaveBeenCalledWith({
        records: [{ recordType: 'url', data: 'https://wherehouse.local/scan/ITM-001' }],
      });
    } finally {
      win.NDEFReader = prev;
    }
  });
});
