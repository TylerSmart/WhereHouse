import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatBadgeModule } from '@angular/material/badge';
import { MatButtonModule } from '@angular/material/button';
import { MatRippleModule } from '@angular/material/core';
import { MatDialog } from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatToolbarModule } from '@angular/material/toolbar';
import { MatTooltipModule } from '@angular/material/tooltip';
import {
  ActivatedRoute,
  ActivatedRouteSnapshot,
  NavigationEnd,
  Router,
  RouterLink,
  RouterLinkActive,
  RouterOutlet,
} from '@angular/router';
import { filter } from 'rxjs';
import { APP_BRAND_ICON, APP_BRAND_MARK_SRC, APP_NAME } from '../../../app.branding';
import { LocationNodeType, LocationNodeTypes } from '../../../core/models/location.models';
import { AccountService } from '../../../core/services/account/account.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { CheckoutLoadoutService } from '../../../core/services/checkout-loadout/checkout-loadout.service';
import { OfflineQueueService } from '../../../core/services/offline/offline-queue.service';
import { PwaService } from '../../../core/services/pwa/pwa.service';
import { ShellCoordinatorService } from '../../../core/services/shell/shell-coordinator.service';
import { ThemeMode, ThemeService } from '../../../core/services/theme/theme.service';
import { NotificationBellComponent } from '../../notifications/notification-bell/notification-bell.component';
import { CategoryManagerDialogComponent } from '../../dashboard/category-manager-dialog/category-manager-dialog.component';
import { SmartSearchDialogComponent } from '../../dashboard/smart-search-dialog/smart-search-dialog.component';

const THEME_ICONS: Record<ThemeMode, string> = {
  light: 'light_mode',
  dark: 'dark_mode',
  system: 'brightness_auto',
};

const THEME_LABELS: Record<ThemeMode, string> = {
  light: 'Light',
  dark: 'Dark',
  system: 'System',
};

/** Persistent Material 3 navigation shell wrapping authenticated WhereHouse views. */
@Component({
  selector: 'app-shell',
  templateUrl: './app-shell.component.html',
  styleUrl: './app-shell.component.scss',
  host: {
    '(window:keydown)': 'onGlobalKeydown($event)',
    '(window:resize)': 'onWindowResize()',
  },
  imports: [
    RouterOutlet,
    RouterLink,
    RouterLinkActive,
    MatBadgeModule,
    MatButtonModule,
    MatDividerModule,
    MatIconModule,
    MatMenuModule,
    MatRippleModule,
    MatToolbarModule,
    MatTooltipModule,
    NotificationBellComponent,
  ],
})
export class AppShellComponent implements OnInit {
  protected readonly appName = APP_NAME;
  protected readonly brandIcon = APP_BRAND_ICON;
  protected readonly brandMarkSrc = APP_BRAND_MARK_SRC;
  protected readonly LocationNodeTypes = LocationNodeTypes;

  protected readonly authService = inject(AuthService);
  protected readonly accountService = inject(AccountService);
  protected readonly pwaService = inject(PwaService);
  protected readonly offlineQueue = inject(OfflineQueueService);
  protected readonly themeService = inject(ThemeService);
  protected readonly shellCoordinator = inject(ShellCoordinatorService);
  private readonly checkoutLoadoutService = inject(CheckoutLoadoutService);
  private readonly dialog = inject(MatDialog);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);

  readonly isFullWidth = signal<boolean>(false);
  readonly isInventoryRoute = signal<boolean>(true);
  protected readonly isRemountingOutlet = signal<boolean>(false);
  private remountTimerId: ReturnType<typeof setTimeout> | null = null;
  private wasMobileViewport = typeof window !== 'undefined' ? window.innerWidth <= 768 : false;

  readonly cartCount = computed(() => this.checkoutLoadoutService.cartItems().length);
  readonly actionCenterAlertCount = this.shellCoordinator.actionCenterAlertCount;
  readonly themeIcon = computed(() => THEME_ICONS[this.themeService.mode()]);
  readonly themeLabel = computed(() => THEME_LABELS[this.themeService.mode()]);

  constructor() {
    this.router.events
      .pipe(
        filter((event): event is NavigationEnd => event instanceof NavigationEnd),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(() => {
        this.syncRouteState();
      });

    this.authService.backendRecovered$
      ?.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((bootedWhileOffline) => {
        if (bootedWhileOffline && this.dialog.openDialogs.length === 0) {
          this.remountActiveView();
        }
      });

    this.destroyRef.onDestroy(() => {
      if (this.remountTimerId !== null) {
        clearTimeout(this.remountTimerId);
        this.remountTimerId = null;
      }
    });
  }

  ngOnInit(): void {
    this.syncRouteState();
  }

  onGlobalKeydown(event: KeyboardEvent): void {
    if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') {
      event.preventDefault();
      this.triggerSmartSearch();
    }
  }

  onWindowResize(): void {
    if (typeof window === 'undefined') {
      return;
    }
    const isMobile = window.innerWidth <= 768;
    if (isMobile !== this.wasMobileViewport) {
      this.wasMobileViewport = isMobile;
      this.shellCoordinator.setSidebarOpen(!isMobile);
    }
  }

  triggerSmartSearch(): void {
    const existing = this.dialog.openDialogs?.find(
      (d) => d.componentInstance instanceof SmartSearchDialogComponent,
    );
    if (existing) {
      existing.close();
      return;
    }

    this.runOnInventory(() => this.shellCoordinator.openSmartSearch(''));
  }

  triggerScanner(): void {
    this.runOnInventory(() => this.shellCoordinator.openScanner());
  }

  triggerRapidIntake(): void {
    const locId = this.shellCoordinator.activeLocationId() ?? undefined;
    this.runOnInventory(() => this.shellCoordinator.openRapidIntake(locId));
  }

  triggerCreateItem(): void {
    this.runOnInventory(() => this.shellCoordinator.openCreateItem());
  }

  triggerCreateLocation(nodeType: LocationNodeType): void {
    this.runOnInventory(() => this.shellCoordinator.openCreateLocation(nodeType));
  }

  openCategoryManager(): void {
    const ref = this.dialog.open(CategoryManagerDialogComponent, {
      width: '680px',
      maxWidth: '95vw',
      autoFocus: 'dialog',
    });

    ref.afterClosed().subscribe(() => {
      this.shellCoordinator.requestRefresh();
    });
  }

  onLogout(): void {
    this.authService.logout();
  }

  async onSyncOfflineQueue(): Promise<void> {
    await this.offlineQueue.syncNow();
  }

  async onClearOfflineQueue(): Promise<void> {
    await this.offlineQueue.clearQueue();
  }

  private remountActiveView(): void {
    if (this.remountTimerId !== null) {
      clearTimeout(this.remountTimerId);
    }
    this.isRemountingOutlet.set(true);
    this.remountTimerId = setTimeout(() => {
      this.remountTimerId = null;
      this.isRemountingOutlet.set(false);
    }, 0);
  }

  private runOnInventory(action: () => void): void {
    if (this.isInventoryRoute()) {
      action();
      return;
    }

    this.router.navigate(['/dashboard']).then(() => {
      setTimeout(() => action(), 0);
    });
  }

  private syncRouteState(): void {
    this.isFullWidth.set(this.resolveFullWidthFlag());
    this.isInventoryRoute.set(this.resolveIsInventoryRoute());
  }

  private resolveFullWidthFlag(): boolean {
    let active: ActivatedRouteSnapshot | null =
      this.router.routerState?.snapshot?.root ?? this.route.snapshot ?? null;
    let fullWidth = false;
    while (active) {
      if (active.data?.['fullWidth'] !== undefined) {
        fullWidth = Boolean(active.data['fullWidth']);
      }
      active = active.firstChild;
    }
    return fullWidth;
  }

  private resolveIsInventoryRoute(): boolean {
    const url = this.router.url || '';
    return url === '' || url === '/' || url.startsWith('/dashboard') || url.startsWith('/scan');
  }
}
