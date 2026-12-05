import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { QrCodeDto, QrTargetTypes } from '../../../core/models/qrcode.models';
import { ItemService } from '../../../core/services/item/item.service';
import { LocationService } from '../../../core/services/location/location.service';
import { LabelQueueService } from '../../../core/services/qrcode/label-queue.service';
import { QrCodeService } from '../../../core/services/qrcode/qrcode.service';
import { LabelStudioComponent } from './label-studio.component';

describe('LabelStudioComponent', () => {
  let component: LabelStudioComponent;
  let fixture: ComponentFixture<LabelStudioComponent>;

  const mockLocationService = {
    getLocations: vi.fn(),
  };

  const mockItemService = {
    getItems: vi.fn(),
  };

  const mockQrCodeService = {
    generateBatch: vi.fn(),
  };

  let labelQueueService: LabelQueueService;

  const mockLocation = {
    id: 'loc-1',
    parentId: null,
    name: 'Garage Shelf',
    shortCode: 'LOC-001',
    nodeType: 0 as const,
    description: null,
    icon: 'location_on',
    containerStyle: null,
    primaryColor: '#006494',
    accentColor: null,
    colorLabel: null,
    isPrivate: false,
    ownerId: 'u-1',
    fullPath: 'Garage Shelf',
    breadcrumbs: [],
    childCount: 0,
    createdAt: '2026-10-18T00:00:00Z',
    modifiedAt: '2026-10-18T00:00:00Z',
  };

  const mockItem = {
    id: 'itm-1',
    shortCode: 'ITM-001',
    name: 'Hammer',
    description: null,
    aliases: [],
    tags: [],
    itemType: 0 as const,
    status: 0 as const,
    condition: 0 as const,
    homeLocationId: 'loc-1',
    homeLocationName: 'Garage Shelf',
    homeLocationShortCode: 'LOC-001',
    homeLocationFullPath: 'Garage Shelf',
    categoryId: null,
    categoryName: null,
    parentItemId: null,
    parentItemName: null,
    brand: 'Stanley',
    modelNumber: null,
    serialNumber: null,
    currentQuantity: 1,
    unit: 'ea',
    minQuantity: null,
    isLowStock: false,
    isIncompleteKit: false,
    incompleteKitWarnings: [],
    purchaseDate: null,
    retailer: null,
    purchasePrice: null,
    estimatedReplacementValue: null,
    returnWindowEndDate: null,
    warrantyExpirationDate: null,
    warrantyNotes: null,
    isPrivate: false,
    ownerId: 'u-1',
    attributeValues: [],
    childItems: [],
    lastTouchedAt: '2026-10-18T00:00:00Z',
    createdAt: '2026-10-18T00:00:00Z',
    modifiedAt: '2026-10-18T00:00:00Z',
  };

  beforeEach(() => {
    vi.clearAllMocks();
    mockLocationService.getLocations.mockReturnValue(of([mockLocation]));
    mockItemService.getItems.mockReturnValue(of([mockItem]));

    TestBed.configureTestingModule({
      imports: [LabelStudioComponent],
      providers: [
        { provide: LocationService, useValue: mockLocationService },
        { provide: ItemService, useValue: mockItemService },
        { provide: QrCodeService, useValue: mockQrCodeService },
      ],
    });

    labelQueueService = TestBed.inject(LabelQueueService);
    labelQueueService.enqueueLabels([
      {
        code: 'BIN-001',
        title: 'Electronics Bin',
        subtitle: 'Storage Closet',
        badgeText: 'BIN',
        primaryColor: null,
        accentColor: null,
      },
    ]);

    fixture = TestBed.createComponent(LabelStudioComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('initializes with preselected queue items and singular pluralization text', () => {
    expect(component.printQueue().length).toBe(1);
    expect(component.printQueue()[0].code).toBe('BIN-001');
    expect(component.queueCountLabel()).toBe('1 label');
  });

  it('addLocationToQueue adds selected location to print queue', () => {
    component.addLocationToQueue('loc-1');
    expect(component.printQueue().length).toBe(2);
    expect(component.printQueue()[1].code).toBe('LOC-001');
    expect(component.queueCountLabel()).toBe('2 labels');
  });

  it('addItemToQueue adds selected item to print queue', () => {
    component.addItemToQueue('itm-1');
    expect(component.printQueue().length).toBe(2);
    expect(component.printQueue()[1].code).toBe('ITM-001');
  });

  it('mintBlankBatch calls qrcodeService.generateBatch and queues newly minted stickers', () => {
    const mockMinted: QrCodeDto[] = [
      {
        id: 'qr-1',
        token: 'QR-0001',
        targetType: QrTargetTypes.Unassigned,
        labelNote: '2026 stickers',
        printedCount: 1,
        createdByUserId: 'u-1',
        createdAt: '2026-10-18T00:00:00Z',
        modifiedAt: '2026-10-18T00:00:00Z',
      },
      {
        id: 'qr-2',
        token: 'QR-0002',
        targetType: QrTargetTypes.Unassigned,
        labelNote: '2026 stickers',
        printedCount: 1,
        createdByUserId: 'u-1',
        createdAt: '2026-10-18T00:00:00Z',
        modifiedAt: '2026-10-18T00:00:00Z',
      },
    ];
    mockQrCodeService.generateBatch.mockReturnValue(of(mockMinted));

    component.batchCount.set(2);
    component.batchNote.set('2026 stickers');
    component.mintBlankBatch();

    expect(mockQrCodeService.generateBatch).toHaveBeenCalledWith({
      count: 2,
      prefix: 'QR',
      labelNote: '2026 stickers',
    });
    expect(component.printQueue().length).toBe(3);
    expect(component.printQueue()[1].code).toBe('QR-0001');
    expect(component.printQueue()[2].code).toBe('QR-0002');
  });

  it('calculates spacer cells correctly for partial sheet reuse', () => {
    component.selectedPresetId.set('avery-5160');
    component.startRow.set(2);
    component.startColumn.set(2);

    expect(component.spacerArray().length).toBe(4);
  });

  it('triggerPrint calls window.print', () => {
    const printSpy = vi.spyOn(window, 'print').mockImplementation(() => {
      /* no-op for test */
    });
    component.triggerPrint();
    expect(printSpy).toHaveBeenCalled();
  });
});
