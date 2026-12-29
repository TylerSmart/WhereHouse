import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideAnimationsAsync } from '@angular/platform-browser/animations/async';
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
        provideAnimationsAsync('noop'),
        provideRouter([]),
        { provide: CheckoutLoadoutService, useValue: mockCheckoutLoadoutService },
        { provide: ItemService, useValue: mockItemService },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(LoadoutsWorkspaceComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should render loadout templates and switch between workspace tabs', async () => {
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
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Camp Lantern');
  });

  it('should clear coordinator fallback items if already loaded', () => {
    const shell = TestBed.inject(ShellCoordinatorService);
    expect(shell.allItems().length).toBe(0);
  });

  it('should render standardized M3 page header with singular count pill and Cancel button in create panel', () => {
    const el: HTMLElement = fixture.nativeElement;
    const titleRow = el.querySelector('.header-titles .title-row');
    const actions = el.querySelector('.header-actions');

    expect(titleRow?.querySelector('.page-title')?.textContent).toContain(
      'Loadouts & Project Cart',
    );
    expect(titleRow?.querySelector('.count-pill')?.textContent?.trim()).toBe('1 template');
    expect(actions?.querySelectorAll('a, button').length).toBe(2);

    component.toggleCreatingNew();
    fixture.detectChanges();

    const panel = el.querySelector('.new-loadout-panel');
    expect(panel).toBeTruthy();
    const formButtons = Array.from(panel?.querySelectorAll('.form-actions button') ?? []).map((b) =>
      b.textContent?.trim(),
    );
    expect(formButtons.some((t) => t?.includes('Cancel'))).toBe(true);
    expect(formButtons.some((t) => t?.includes('Save Template'))).toBe(true);
  });
});
