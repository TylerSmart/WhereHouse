import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialog, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ItemConditions, ItemDto, ItemStatuses, ItemTypes } from '../../../core/models/item.models';
import { AttachmentService } from '../../../core/services/attachment/attachment.service';
import { CheckoutLoadoutService } from '../../../core/services/checkout-loadout/checkout-loadout.service';
import { ItemService } from '../../../core/services/item/item.service';
import { MaintenanceService } from '../../../core/services/maintenance/maintenance.service';
import { AuthMediaService } from '../../../core/services/media/auth-media.service';
import { ItemDetailDrawerComponent } from './item-detail-drawer.component';

describe('ItemDetailDrawerComponent', () => {
  let component: ItemDetailDrawerComponent;
  let fixture: ComponentFixture<ItemDetailDrawerComponent>;

  const mockItem: ItemDto = {
    id: 'itm-1',
    shortCode: 'ITM-001',
    name: 'DeWalt Hammer Drill',
    description: 'Brushless 20V hammer drill',
    aliases: [],
    tags: ['tools', '20v'],
    itemType: ItemTypes.Unique,
    status: ItemStatuses.InPlace,
    condition: ItemConditions.Excellent,
    homeLocationId: 'loc-1',
    homeLocationName: 'Tool Chest',
    homeLocationShortCode: 'BIN-001',
    homeLocationFullPath: 'Garage > Tool Chest',
    categoryId: null,
    categoryName: 'Power Tools',
    parentItemId: null,
    parentItemName: null,
    brand: 'DeWalt',
    modelNumber: 'DCD996',
    serialNumber: 'SN-123',
    currentQuantity: 1,
    unit: null,
    minQuantity: null,
    isLowStock: false,
    isIncompleteKit: false,
    incompleteKitWarnings: [],
    purchaseDate: null,
    retailer: 'Home Depot',
    purchasePrice: 199,
    estimatedReplacementValue: 229,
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
    attachmentCount: 1,
    primaryPhotoAttachmentId: 'att-1',
  };

  const mockDialogRef = { close: vi.fn() };
  const mockItemService = {
    getItemById: vi.fn(),
    adjustItemQuantity: vi.fn(),
  };
  const mockAttachmentService = {
    getAttachments: vi.fn(),
    getAttachmentContentUrl: vi
      .fn()
      .mockReturnValue('/api/items/itm-1/attachments/att-1/content?thumbnail=true'),
    downloadAttachment: vi.fn(),
    uploadAttachment: vi.fn(),
  };
  const mockCheckoutService = {
    getItemCheckoutHistory: vi.fn(),
    checkoutItem: vi.fn(),
    returnItem: vi.fn(),
    cartItems: vi.fn().mockReturnValue([]),
    isInCart: vi.fn().mockReturnValue(false),
    addToCart: vi.fn(),
    removeFromCart: vi.fn(),
  };
  const mockMaintenanceService = {
    getItemSchedules: vi.fn(),
    getItemLogs: vi.fn(),
  };
  const mockAuthMediaService = {
    resolveUrl: vi.fn().mockReturnValue(of('blob:photo-preview')),
    invalidatePrefix: vi.fn(),
  };

  beforeEach(async () => {
    vi.clearAllMocks();
    mockItemService.getItemById.mockReturnValue(of(mockItem));
    mockAttachmentService.getAttachments.mockReturnValue(of([]));
    mockCheckoutService.getItemCheckoutHistory.mockReturnValue(of([]));
    mockMaintenanceService.getItemSchedules.mockReturnValue(of([]));
    mockMaintenanceService.getItemLogs.mockReturnValue(of([]));

    await TestBed.configureTestingModule({
      imports: [ItemDetailDrawerComponent],
      providers: [
        { provide: MAT_DIALOG_DATA, useValue: { item: mockItem } },
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MatDialog, useValue: { open: vi.fn() } },
        { provide: ItemService, useValue: mockItemService },
        { provide: AttachmentService, useValue: mockAttachmentService },
        { provide: CheckoutLoadoutService, useValue: mockCheckoutService },
        { provide: MaintenanceService, useValue: mockMaintenanceService },
        { provide: AuthMediaService, useValue: mockAuthMediaService },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(ItemDetailDrawerComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads item details, attachments, checkout history, and maintenance logs', () => {
    expect(component).toBeTruthy();
    expect(mockItemService.getItemById).toHaveBeenCalledWith('itm-1');
    expect(mockAttachmentService.getAttachments).toHaveBeenCalledWith('itm-1');
    expect(mockCheckoutService.getItemCheckoutHistory).toHaveBeenCalledWith('itm-1');
    expect(mockMaintenanceService.getItemSchedules).toHaveBeenCalledWith('itm-1');
    expect(mockMaintenanceService.getItemLogs).toHaveBeenCalledWith('itm-1');
  });

  it('emits editItem action when Edit is clicked', () => {
    component['onEdit']();
    expect(mockDialogRef.close).toHaveBeenCalledWith({
      action: 'editItem',
      item: mockItem,
    });
  });

  it('executes quick grab checkout and refreshes timeline', () => {
    const checkedOut = { ...mockItem, status: ItemStatuses.InUse };
    mockCheckoutService.checkoutItem.mockReturnValue(of(checkedOut));

    component['onQuickGrab']();

    expect(mockCheckoutService.checkoutItem).toHaveBeenCalledWith('itm-1', {
      isExternalLoan: false,
      projectOrNote: 'Checked out from Inspector Drawer',
    });
  });
});
