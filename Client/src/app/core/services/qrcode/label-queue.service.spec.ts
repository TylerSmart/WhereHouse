import { TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it } from 'vitest';
import { PrintableLabelItem } from '../../models/qrcode.models';
import { LabelQueueService } from './label-queue.service';

describe('LabelQueueService', () => {
  let service: LabelQueueService;

  const sampleLabel: PrintableLabelItem = {
    code: 'BIN-001',
    title: 'Garage Tote',
    subtitle: 'Garage > Shelf 1',
    badgeText: 'TOTE',
    primaryColor: '#2563eb',
    accentColor: null,
  };

  beforeEach(() => {
    TestBed.configureTestingModule({});
    service = TestBed.inject(LabelQueueService);
  });

  it('enqueues and consumes pending labels once', () => {
    service.enqueueLabels([sampleLabel]);

    const first = service.consumePendingLabels();
    expect(first).toEqual([sampleLabel]);

    const second = service.consumePendingLabels();
    expect(second).toEqual([]);
  });

  it('ignores empty label batches', () => {
    service.enqueueLabels([]);
    expect(service.consumePendingLabels()).toEqual([]);
  });
});
