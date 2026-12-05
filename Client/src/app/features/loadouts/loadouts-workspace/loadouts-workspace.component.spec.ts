import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { ItemDto, ItemTypes } from '../../../core/models/item.models';
import { CheckoutLoadoutService } from '../../../core/services/checkout-loadout/checkout-loadout.service';
import { ItemService } from '../../../core/services/item/item.service';
import { ShellCoordinatorService } from '../../../core/services/shell/shell-coordinator.service';
import { LoadoutsWorkspaceComponent } from './loadouts-workspace.component';

describe('LoadoutsWorkspaceComponent', () => {
  let component: LoadoutsWorkspaceComponent;
  let fixture: ComponentFixture<LoadoutsWorkspaceComponent>;

  const mockCartItems = signal<ItemDto[]>([]);
  const mockCheckoutLoadoutService = {
    cartItems: mockCartItems.asReadonly(),
    getLoadouts: vi.fn(() =>
      of([
        {
          id: 'lo-1',
          name: 'Weekend Camp Kit',
          description: 'Tent + Stove',
          status: 0,
          totalItemCount: 2,
          checkedOutItemCount: 0,
          preFlightWarningCount: 0,
          preFlightWarnings: [],
          pickListStops: [],
          items: [],
        },
      ]),
    ),
    getActiveCheckouts: vi.fn(() => of([])),
    createLoadout: vi.fn(),
    deleteLoadout: vi.fn(),
    checkoutLoadout: vi.fn(),
    packBackLoadout: vi.fn(),
    batchCheckout: vi.fn(),
    returnItem: vi.fn(),
    removeFromCart: vi.fn(),
    clearCart: vi.fn(),
  };

  const mockItemService = {
    getItems: vi.fn(() => of([])),
  };

  beforeEach(async () => {
    mockCartItems.set([]);
    mockCheckoutLoadoutService.getLoadouts.mockClear();
    mockCheckoutLoadoutService.getActiveCheckouts.mockClear();

    await TestBed.configureTestingModule({
      imports: [LoadoutsWorkspaceComponent],
      providers: [
        provideRouter([]),
        { provide: CheckoutLoadoutService, useValue: mockCheckoutLoadoutService },
        { provide: ItemService, useValue: mockItemService },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(LoadoutsWorkspaceComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should render loadout templates and switch between workspace tabs', () => {
    expect(component).toBeTruthy();
    expect(mockCheckoutLoadoutService.getLoadouts).toHaveBeenCalled();
    expect(fixture.nativeElement.textContent).toContain('Weekend Camp Kit');

    component.setActiveTab('loans');
    expect(mockCheckoutLoadoutService.getActiveCheckouts).toHaveBeenCalled();

    component.setActiveTab('cart');
    mockCartItems.set([
      {
        id: 'itm-1',
        shortCode: 'ITM-001',
        name: 'Camp Lantern',
        itemType: ItemTypes.Unique,
        currentQuantity: 1,
        status: 0,
        condition: 0,
        isPrivate: false,
        homeLocationFullPath: 'Garage / Shelf A',
        createdAt: '2026-01-01T00:00:00Z',
        isOverdueLoan: false,
        isIncompleteKit: false,
        incompleteKitWarnings: [],
      } as unknown as ItemDto,
    ]);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Camp Lantern');
  });

  it('should clear coordinator fallback items if already loaded', () => {
    const shell = TestBed.inject(ShellCoordinatorService);
    expect(shell.allItems().length).toBe(0);
  });
});
