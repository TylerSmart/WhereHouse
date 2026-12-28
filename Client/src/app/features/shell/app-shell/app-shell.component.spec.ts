import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { Router, provideRouter } from '@angular/router';
import { Subject, of } from 'rxjs';
import { APP_NAME } from '../../../app.branding';
import { AccountService } from '../../../core/services/account/account.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { CheckoutLoadoutService } from '../../../core/services/checkout-loadout/checkout-loadout.service';
import { NotificationService } from '../../../core/services/notification/notification.service';
import { OfflineQueueService } from '../../../core/services/offline/offline-queue.service';
import { PwaService } from '../../../core/services/pwa/pwa.service';
import { ShellCoordinatorService } from '../../../core/services/shell/shell-coordinator.service';
import { ThemeService } from '../../../core/services/theme/theme.service';
import { SmartSearchDialogComponent } from '../../dashboard/smart-search-dialog/smart-search-dialog.component';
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
  const mockCanCheckForUpdate = signal<boolean>(false);
  const mockIsCheckingForUpdate = signal<boolean>(false);
  const mockUnreadCount = signal<number>(0);
  const mockOfflineOnline = signal<boolean>(true);
  const mockOfflinePending = signal<number>(0);
  const mockOfflineSyncing = signal<boolean>(false);
  const mockOfflineError = signal<string | null>(null);

  const mockAuthService = {
    currentUser: () => ({ id: 'u1', username: 'warehouse_pro', email: 'pro@wherehouse.local' }),
    isAuthenticated: () => true,
    isBackendUnreachable: mockIsBackendUnreachable.asReadonly(),
    isRetryingConnection: mockIsRetryingConnection.asReadonly(),
    backendRecovered$: new Subject<boolean>(),
    retryConnectionNow: vi.fn(),
    logout: vi.fn(),
  };

  const mockNotificationService = {
    unreadCount: mockUnreadCount.asReadonly(),
    refreshUnreadCountSafe: vi.fn(),
    syncBrowserTimeZoneSafe: vi.fn(),
    getFeed: vi.fn(() => of({ unreadCount: mockUnreadCount(), items: [] })),
    markAllRead: vi.fn(() => of(undefined)),
    markRead: vi.fn(() => of(undefined)),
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
    canCheckForUpdate: mockCanCheckForUpdate.asReadonly(),
    isCheckingForUpdate: mockIsCheckingForUpdate.asReadonly(),
    promptInstall: vi.fn(),
    applyUpdate: vi.fn(),
    checkForUpdateManually: vi.fn(),
    setAppBadge: vi.fn().mockResolvedValue(undefined),
    clearAppBadge: vi.fn().mockResolvedValue(undefined),
  };

  const mockOfflineQueue = {
    isOnline: mockOfflineOnline.asReadonly(),
    pendingCount: mockOfflinePending.asReadonly(),
    isSyncing: mockOfflineSyncing.asReadonly(),
    lastSyncError: mockOfflineError.asReadonly(),
    syncNow: vi.fn().mockResolvedValue(0),
    clearQueue: vi.fn().mockResolvedValue(undefined),
  };

  const mockDialog = {
    open: vi.fn().mockReturnValue({ afterClosed: () => of(undefined) }),
    openDialogs: [] as { componentInstance: unknown; close: ReturnType<typeof vi.fn> }[],
  };

  beforeEach(async () => {
    mockIsBackendUnreachable.set(false);
    mockIsRetryingConnection.set(false);
    mockCartItems.set([]);
    mockCanShowInstallOption.set(false);
    mockUpdateAvailable.set(false);
    mockIsApplyingUpdate.set(false);
    mockCanCheckForUpdate.set(false);
    mockIsCheckingForUpdate.set(false);
    mockUnreadCount.set(0);
    mockOfflineOnline.set(true);
    mockOfflinePending.set(0);
    mockOfflineSyncing.set(false);
    mockOfflineError.set(null);
    mockOfflineQueue.syncNow.mockClear();
    mockOfflineQueue.clearQueue.mockClear();
    mockAuthService.logout.mockClear();
    mockNotificationService.refreshUnreadCountSafe.mockClear();
    mockAuthService.retryConnectionNow.mockClear();
    mockPwaService.promptInstall.mockClear();
    mockPwaService.applyUpdate.mockClear();
    mockPwaService.checkForUpdateManually.mockClear();

    await TestBed.configureTestingModule({
      imports: [AppShellComponent],
      providers: [
        provideRouter([]),
        { provide: MatDialog, useValue: mockDialog },
        { provide: AuthService, useValue: mockAuthService },
        { provide: AccountService, useValue: mockAccountService },
        { provide: NotificationService, useValue: mockNotificationService },
        { provide: ThemeService, useValue: mockThemeService },
        { provide: CheckoutLoadoutService, useValue: mockCheckoutLoadoutService },
        { provide: PwaService, useValue: mockPwaService },
        { provide: OfflineQueueService, useValue: mockOfflineQueue },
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

  it('syncs PWA app badge when notification unread count updates', () => {
    mockPwaService.setAppBadge.mockClear();
    mockUnreadCount.set(3);
    fixture.detectChanges();
    expect(mockPwaService.setAppBadge).toHaveBeenCalledWith(3);
  });

  it('should open and toggle Smart Search via Ctrl+K global shortcut and render circular icon actions', () => {
    const searchBtns = fixture.nativeElement.querySelectorAll('[data-testid="global-search-btn"]');
    expect(searchBtns.length).toBe(1);
    expect((searchBtns[0] as HTMLElement).hasAttribute('mat-icon-button')).toBe(true);
    const quickAddBtn = fixture.nativeElement.querySelector('button.quick-add-btn');
    expect(quickAddBtn?.hasAttribute('mat-icon-button')).toBe(true);

    const queries: string[] = [];
    shellCoordinator.openSmartSearchRequested$.subscribe((q) => queries.push(q));

    const event = new KeyboardEvent('keydown', { key: 'k', ctrlKey: true, cancelable: true });
    component.onGlobalKeydown(event);

    expect(event.defaultPrevented).toBe(true);
    expect(queries).toEqual(['']);

    const mockClose = vi.fn();
    mockDialog.openDialogs.push({
      componentInstance: Object.create(SmartSearchDialogComponent.prototype),
      close: mockClose,
    });
    const toggleEvent = new KeyboardEvent('keydown', { key: 'k', ctrlKey: true, cancelable: true });
    component.onGlobalKeydown(toggleEvent);
    expect(mockClose).toHaveBeenCalledTimes(1);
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

  it('shows Check for Updates in user menu when installed without an update and swaps to Update App when ready', () => {
    mockCanCheckForUpdate.set(true);
    mockUpdateAvailable.set(false);
    fixture.detectChanges();

    const userMenuBtn = fixture.nativeElement.querySelector(
      'button.user-profile-btn',
    ) as HTMLButtonElement;
    userMenuBtn.click();
    fixture.detectChanges();

    const checkBtn = document.querySelector(
      '[data-testid="pwa-check-update-menu-item"]',
    ) as HTMLButtonElement | null;
    expect(checkBtn).toBeTruthy();
    expect(checkBtn?.disabled).toBe(false);
    expect(checkBtn?.textContent).toContain('Check for Updates');
    expect(document.querySelector('[data-testid="pwa-update-menu-item"]')).toBeNull();

    checkBtn?.click();
    expect(mockPwaService.checkForUpdateManually).toHaveBeenCalledTimes(1);

    mockIsCheckingForUpdate.set(true);
    fixture.detectChanges();
    userMenuBtn.click();
    fixture.detectChanges();

    const checkingBtn = document.querySelector(
      '[data-testid="pwa-check-update-menu-item"]',
    ) as HTMLButtonElement | null;
    expect(checkingBtn?.disabled).toBe(true);
    expect(checkingBtn?.textContent).toContain('Checking for Updates...');

    (document.querySelector('.cdk-overlay-backdrop') as HTMLElement | null)?.click();
    fixture.detectChanges();

    mockUpdateAvailable.set(true);
    fixture.detectChanges();
    userMenuBtn.click();
    fixture.detectChanges();

    expect(document.querySelector('[data-testid="pwa-check-update-menu-item"]')).toBeNull();
    expect(document.querySelector('[data-testid="pwa-update-menu-item"]')).toBeTruthy();
  });

  it('shows offline sync banner when offline or pending changes exist and allows manual sync', () => {
    expect(fixture.nativeElement.querySelector('[data-testid="offline-sync-banner"]')).toBeNull();

    mockOfflineOnline.set(false);
    mockOfflinePending.set(2);
    fixture.detectChanges();

    const banner: HTMLElement | null = fixture.nativeElement.querySelector(
      '[data-testid="offline-sync-banner"]',
    );
    expect(banner?.textContent).toContain('2 queued changes');

    mockOfflineOnline.set(true);
    fixture.detectChanges();
    const syncBtn = fixture.nativeElement.querySelector(
      '[data-testid="offline-sync-now-btn"]',
    ) as HTMLButtonElement | null;
    syncBtn?.click();
    expect(mockOfflineQueue.syncNow).toHaveBeenCalledTimes(1);
  });
});
