import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { AccountService } from '../../../core/services/account/account.service';
import { ActionCenterService } from '../../../core/services/action-center/action-center.service';
import { CheckoutLoadoutService } from '../../../core/services/checkout-loadout/checkout-loadout.service';
import { ItemService } from '../../../core/services/item/item.service';
import { MaintenanceService } from '../../../core/services/maintenance/maintenance.service';
import { ActionCenterWorkspaceComponent } from './action-center-workspace.component';

describe('ActionCenterWorkspaceComponent', () => {
  let component: ActionCenterWorkspaceComponent;
  let fixture: ComponentFixture<ActionCenterWorkspaceComponent>;

  const mockActionCenterService = {
    getOverview: vi.fn(() =>
      of({
        totalAlertsCount: 2,
        outOfPlaceCount: 0,
        activeLoansCount: 1,
        overdueLoansCount: 1,
        maintenanceDueCount: 1,
        maintenanceOverdueCount: 0,
        expiringCoverageCount: 0,
        lowStockCount: 0,
        outOfPlaceItems: [],
        externalLoans: [
          {
            itemId: 'itm-1',
            shortCode: 'ITM-001',
            name: 'Extension Cord',
            borrowerName: 'Sarah',
            isOverdue: true,
          },
        ],
        dueMaintenanceSchedules: [],
        expiringCoverages: [],
        lowStockItems: [],
      }),
    ),
    getChannels: vi.fn(() => of([])),
    getRecentDeliveries: vi.fn(() => of([])),
    sendDigest: vi.fn(),
  };

  const mockMaintenanceService = {
    getSummary: vi.fn(() =>
      of({
        totalActiveSchedules: 1,
        overdueCount: 0,
        dueSoonCount: 1,
        upToDateCount: 0,
        schedules: [],
        recentLogs: [],
      }),
    ),
  };

  const mockItemService = {
    getItems: vi.fn(() => of([])),
    adjustQuantity: vi.fn(),
  };

  const mockCheckoutLoadoutService = {
    returnItem: vi.fn(),
  };

  const mockAccountService = {
    openAccountSettingsDialog: vi.fn(),
  };

  beforeEach(async () => {
    mockAccountService.openAccountSettingsDialog.mockClear();
    await TestBed.configureTestingModule({
      imports: [ActionCenterWorkspaceComponent],
      providers: [
        provideRouter([]),
        { provide: AccountService, useValue: mockAccountService },
        { provide: ActionCenterService, useValue: mockActionCenterService },
        { provide: MaintenanceService, useValue: mockMaintenanceService },
        { provide: ItemService, useValue: mockItemService },
        { provide: CheckoutLoadoutService, useValue: mockCheckoutLoadoutService },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(ActionCenterWorkspaceComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should render alert metrics, switch to maintenance, and open notification settings', () => {
    expect(component).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('Extension Cord');

    component.setActiveTab('maintenance');
    expect(mockMaintenanceService.getSummary).toHaveBeenCalled();

    const settingsBtn = fixture.nativeElement.querySelector(
      '[data-testid="upkeep-notification-settings-btn"]',
    ) as HTMLButtonElement | null;
    expect(settingsBtn).not.toBeNull();
    settingsBtn?.click();
    expect(mockAccountService.openAccountSettingsDialog).toHaveBeenCalledWith('notifications');
  });
});
