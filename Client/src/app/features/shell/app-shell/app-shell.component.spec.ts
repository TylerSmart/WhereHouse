import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { Router, provideRouter } from '@angular/router';
import { Subject, of } from 'rxjs';
import { APP_NAME } from '../../../app.branding';
import { AccountService } from '../../../core/services/account/account.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { CheckoutLoadoutService } from '../../../core/services/checkout-loadout/checkout-loadout.service';
import { PwaService } from '../../../core/services/pwa/pwa.service';
import { ShellCoordinatorService } from '../../../core/services/shell/shell-coordinator.service';
import { ThemeService } from '../../../core/services/theme/theme.service';
import { AppShellComponent } from './app-shell.component';

@Component({ template: '<p>Dummy</p>' })
class DummyRouteComponent {}

describe('AppShellComponent', () => {
  let component: AppShellComponent;
  let fixture: ComponentFixture<AppShellComponent>;
  let shellCoordinator: ShellCoordinatorService;

  const mockIsBackendUnreachable = signal<boolean>(false);
  const mockIsRetryingConnection = signal<boolean>(false);
  const mockCartItems = signal<unknown[]>([]);
  const mockCanShowInstallOption = signal<boolean>(false);
  const mockUpdateAvailable = signal<boolean>(false);
  const mockIsApplyingUpdate = signal<boolean>(false);

  const mockAuthService = {
    currentUser: () => ({ id: 'u1', username: 'warehouse_pro', email: 'pro@wherehouse.local' }),
    isBackendUnreachable: mockIsBackendUnreachable.asReadonly(),
    isRetryingConnection: mockIsRetryingConnection.asReadonly(),
    backendRecovered$: new Subject<boolean>(),
    retryConnectionNow: vi.fn(),
    logout: vi.fn(),
  };

  const mockAccountService = {
    openAccountSettingsDialog: vi.fn(),
  };

  const mockThemeService = {
    mode: () => 'light' as const,
    setMode: vi.fn(),
    openThemeSettingsDialog: vi.fn(),
  };

  const mockCheckoutLoadoutService = {
    cartItems: mockCartItems.asReadonly(),
  };

  const mockPwaService = {
    canShowInstallOption: mockCanShowInstallOption.asReadonly(),
    updateAvailable: mockUpdateAvailable.asReadonly(),
    isApplyingUpdate: mockIsApplyingUpdate.asReadonly(),
    promptInstall: vi.fn(),
    applyUpdate: vi.fn(),
    setAppBadge: vi.fn().mockResolvedValue(undefined),
    clearAppBadge: vi.fn().mockResolvedValue(undefined),
  };

  const mockDialog = {
    open: vi.fn().mockReturnValue({ afterClosed: () => of(undefined) }),
  };

  beforeEach(async () => {
    mockIsBackendUnreachable.set(false);
    mockIsRetryingConnection.set(false);
    mockCartItems.set([]);
    mockAuthService.logout.mockClear();
    mockAuthService.retryConnectionNow.mockClear();

    await TestBed.configureTestingModule({
      imports: [AppShellComponent],
      providers: [
        provideRouter([]),
        { provide: MatDialog, useValue: mockDialog },
        { provide: AuthService, useValue: mockAuthService },
        { provide: AccountService, useValue: mockAccountService },
        { provide: ThemeService, useValue: mockThemeService },
        { provide: CheckoutLoadoutService, useValue: mockCheckoutLoadoutService },
        { provide: PwaService, useValue: mockPwaService },
      ],
    }).compileComponents();

    shellCoordinator = TestBed.inject(ShellCoordinatorService);
    fixture = TestBed.createComponent(AppShellComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should render branding, top bar actions, and user profile button', () => {
    expect(component).toBeTruthy();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.textContent).toContain(APP_NAME);
    const profileBtn: HTMLButtonElement | null = el.querySelector('button.user-profile-btn');
    expect(profileBtn).toBeTruthy();
    expect(profileBtn?.querySelector('mat-icon')?.textContent?.trim()).toBe('account_circle');
    expect(profileBtn?.textContent).toContain('warehouse_pro');
    expect(mockPwaService.setAppBadge).toHaveBeenCalledWith(0);
  });

  it('syncs PWA app badge when Action Center alert count updates', () => {
    mockPwaService.setAppBadge.mockClear();
    shellCoordinator.actionCenterOverview.set({
      totalAlertsCount: 3,
      outOfPlaceCount: 1,
      activeLoansCount: 0,
      overdueLoansCount: 0,
      maintenanceDueCount: 1,
      maintenanceOverdueCount: 0,
      expiringCoverageCount: 0,
      lowStockCount: 1,
      outOfPlaceItems: [],
      externalLoans: [],
      dueMaintenanceSchedules: [],
      expiringCoverages: [],
      lowStockItems: [],
    });
    fixture.detectChanges();
    expect(mockPwaService.setAppBadge).toHaveBeenCalledWith(3);
  });

  it('should open Smart Search via Ctrl+K global shortcut', () => {
    const queries: string[] = [];
    shellCoordinator.openSmartSearchRequested$.subscribe((q) => queries.push(q));

    const event = new KeyboardEvent('keydown', { key: 'k', ctrlKey: true, cancelable: true });
    component.onGlobalKeydown(event);

    expect(event.defaultPrevented).toBe(true);
    expect(queries).toEqual(['']);
  });

  it('should display connection banner when backend is unreachable and allow retry', () => {
    expect(fixture.nativeElement.querySelector('[data-testid="connection-banner"]')).toBeNull();

    mockIsBackendUnreachable.set(true);
    fixture.detectChanges();

    const banner: HTMLElement | null = fixture.nativeElement.querySelector(
      '[data-testid="connection-banner"]',
    );
    expect(banner).toBeTruthy();

    const retryBtn: HTMLButtonElement | null =
      fixture.nativeElement.querySelector('.connection-retry-btn');
    retryBtn?.click();
    expect(mockAuthService.retryConnectionNow).toHaveBeenCalled();
  });

  it('should toggle full-width class on #main-content from route data', async () => {
    const router = TestBed.inject(Router);
    router.resetConfig([
      { path: 'dashboard', component: DummyRouteComponent, data: { fullWidth: true } },
      { path: 'loadouts', component: DummyRouteComponent },
    ]);

    await router.navigateByUrl('/dashboard');
    await fixture.whenStable();
    fixture.detectChanges();

    const mainEl: HTMLElement | null = fixture.nativeElement.querySelector('#main-content');
    expect(mainEl?.classList.contains('full-width')).toBe(true);

    await router.navigateByUrl('/loadouts');
    await fixture.whenStable();
    fixture.detectChanges();

    expect(mainEl?.classList.contains('full-width')).toBe(false);
  });
});
