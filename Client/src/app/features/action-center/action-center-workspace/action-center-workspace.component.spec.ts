import { ComponentFixture, TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { AccountService } from '../../../core/services/account/account.service';
import { ActionCenterService } from '../../../core/services/action-center/action-center.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { CheckoutLoadoutService } from '../../../core/services/checkout-loadout/checkout-loadout.service';
import { ItemService } from '../../../core/services/item/item.service';
import { MaintenanceService } from '../../../core/services/maintenance/maintenance.service';
import { PushNotificationService } from '../../../core/services/push-notification/push-notification.service';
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

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ActionCenterWorkspaceComponent],
      providers: [
        provideRouter([]),
        {
          provide: AuthService,
          useValue: {
            currentUser: () => ({
              id: 'u1',
              email: 'u1@example.com',
              username: 'u1',
              isAdmin: true,
              role: 'Admin',
            }),
          },
        },
        {
          provide: AccountService,
          useValue: { openAccountSettingsDialog: vi.fn() },
        },
        {
          provide: PushNotificationService,
          useValue: {
            isSupported: signal(true),
            permission: signal('default'),
            isCurrentDeviceSubscribed: signal(false),
            subscriptions: signal([]),
            loadState: vi.fn().mockResolvedValue(undefined),
          },
        },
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

  it('should render alert metrics and load maintenance when switching tabs', () => {
    expect(component).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('Extension Cord');

    component.setActiveTab('maintenance');
    expect(mockMaintenanceService.getSummary).toHaveBeenCalled();

    component.setActiveTab('channels');
    expect(mockActionCenterService.getChannels).toHaveBeenCalled();
    fixture.detectChanges();
    expect(
      fixture.nativeElement.querySelector('[data-testid="manage-pwa-push-btn"]'),
    ).not.toBeNull();
  });
});
