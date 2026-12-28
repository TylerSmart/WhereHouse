import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { CheckoutLoadoutService } from '../checkout-loadout/checkout-loadout.service';
import { ItemService } from '../item/item.service';
import { OfflineQueueService } from './offline-queue.service';

describe('OfflineQueueService', () => {
  let service: OfflineQueueService;

  const mockItemService = {
    adjustQuantity: vi.fn(() => of({ id: 'i1', name: 'Screws', currentQuantity: 5 })),
    bulkUpdateItems: vi.fn(() => of({ updatedCount: 1, updatedItems: [] })),
  };

  const mockCheckoutService = {
    returnItem: vi.fn(() => of({ id: 'i2', name: 'Drill' })),
  };

  beforeEach(() => {
    mockItemService.adjustQuantity.mockClear();
    mockItemService.bulkUpdateItems.mockClear();
    mockCheckoutService.returnItem.mockClear();

    TestBed.configureTestingModule({
      providers: [
        OfflineQueueService,
        { provide: ItemService, useValue: mockItemService },
        { provide: CheckoutLoadoutService, useValue: mockCheckoutService },
      ],
    });

    service = TestBed.inject(OfflineQueueService);
  });

  it('queues offline mutations and replays them FIFO on reconnect', async () => {
    await service.clearQueue();

    await service.enqueue({
      kind: 'adjustQuantity',
      itemId: 'i1',
      itemName: 'Screws',
      request: { delta: 1 },
    });
    await service.enqueue({
      kind: 'returnItem',
      itemId: 'i2',
      itemName: 'Drill',
      request: { returnNote: 'Back in shed' },
    });
    await service.enqueue({
      kind: 'moveItem',
      itemId: 'i3',
      itemName: 'Hammer',
      targetHomeLocationId: 'loc-9',
    });

    expect(service.pendingCount()).toBe(3);

    const replayed = await service.syncNow();
    expect(replayed).toBe(3);
    expect(service.pendingCount()).toBe(0);
    expect(mockItemService.adjustQuantity).toHaveBeenCalledWith('i1', { delta: 1 });
    expect(mockCheckoutService.returnItem).toHaveBeenCalledWith('i2', {
      returnNote: 'Back in shed',
    });
    expect(mockItemService.bulkUpdateItems).toHaveBeenCalledWith({
      itemIds: ['i3'],
      updateHomeLocation: true,
      targetHomeLocationId: 'loc-9',
    });
  });

  it('identifies status 0 as network failure and stops replay when still unreachable', async () => {
    await service.clearQueue();

    expect(service.isNetworkError(new HttpErrorResponse({ status: 0 }))).toBe(true);
    expect(service.isNetworkError(new HttpErrorResponse({ status: 400 }))).toBe(false);

    mockItemService.adjustQuantity.mockReturnValueOnce(
      throwError(() => new HttpErrorResponse({ status: 0 })),
    );

    await service.enqueue({
      kind: 'adjustQuantity',
      itemId: 'i1',
      itemName: 'Nuts',
      request: { delta: 2 },
    });

    const replayed = await service.syncNow();
    expect(replayed).toBe(0);
    expect(service.pendingCount()).toBe(1);
    expect(service.isOnline()).toBe(false);
  });
});
