import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatChipsModule } from '@angular/material/chips';
import { MatDialog } from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatExpansionModule } from '@angular/material/expansion';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTabsModule } from '@angular/material/tabs';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  ConfirmDialogComponent,
  ConfirmDialogData,
} from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import {
  ActionCenterOverviewDto,
  WarrantyOrReturnAlertType,
} from '../../../core/models/action-center.models';
import {
  CompleteMaintenanceTaskRequest,
  CreateMaintenanceScheduleRequest,
  MAINTENANCE_DUE_STATUS_LABELS,
  MAINTENANCE_INTERVAL_LABELS,
  MaintenanceDueStatus,
  MaintenanceDueStatuses,
  MaintenanceIntervalUnit,
  MaintenanceIntervalUnits,
  MaintenanceScheduleDto,
  MaintenanceSummaryDto,
} from '../../../core/models/maintenance.models';
import { AccountService } from '../../../core/services/account/account.service';
import { ActionCenterService } from '../../../core/services/action-center/action-center.service';
import { CheckoutLoadoutService } from '../../../core/services/checkout-loadout/checkout-loadout.service';
import { ItemService } from '../../../core/services/item/item.service';
import { OfflineQueueService } from '../../../core/services/offline/offline-queue.service';
import { MaintenanceService } from '../../../core/services/maintenance/maintenance.service';
import { LabelQueueService } from '../../../core/services/qrcode/label-queue.service';
import { ShellCoordinatorService } from '../../../core/services/shell/shell-coordinator.service';
import {
  ItemDetailDrawerAction,
  ItemDetailDrawerComponent,
} from '../../dashboard/item-detail-drawer/item-detail-drawer.component';
import {
  SearchableSelectComponent,
  SearchableSelectOption,
} from '../../../shared/components/searchable-select/searchable-select.component';
import { ShoppingListDialogComponent } from '../shopping-list-dialog/shopping-list-dialog.component';

export type ActionCenterTab = 'alerts' | 'maintenance';
export type ActionCenterAlertFilter =
  'all' | 'out-of-place' | 'loans' | 'maintenance' | 'warranties' | 'low-stock';

interface MaintenancePreset {
  label: string;
  title: string;
  intervalValue: number;
  intervalUnit: MaintenanceIntervalUnit;
}

/** Workspace for household upkeep alerts, overdue loans, warranties, low stock, and maintenance schedules. */
@Component({
  selector: 'app-action-center-workspace',
  templateUrl: './action-center-workspace.component.html',
  styleUrl: './action-center-workspace.component.scss',
  imports: [
    FormsModule,
    DatePipe,
    CurrencyPipe,
    RouterLink,
    MatFormFieldModule,
    MatInputModule,
    MatButtonModule,
    MatCardModule,
    MatIconModule,
    MatSelectModule,
    MatChipsModule,
    MatCheckboxModule,
    MatExpansionModule,
    MatSlideToggleModule,
    MatDividerModule,
    MatTabsModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
    SearchableSelectComponent,
  ],
})
export class ActionCenterWorkspaceComponent implements OnInit {
  private readonly actionCenterService = inject(ActionCenterService);
  private readonly accountService = inject(AccountService);
  private readonly checkoutLoadoutService = inject(CheckoutLoadoutService);
  private readonly maintenanceService = inject(MaintenanceService);
  private readonly itemService = inject(ItemService);
  private readonly offlineQueue = inject(OfflineQueueService);
  private readonly shellCoordinator = inject(ShellCoordinatorService);
  private readonly labelQueueService = inject(LabelQueueService);
  private readonly dialog = inject(MatDialog);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly availableItems = computed(() => this.shellCoordinator.allItems());
  protected readonly availableItemOptions = computed<SearchableSelectOption<string>[]>(() =>
    this.availableItems().map((itm) => ({
      value: itm.id,
      label: `${itm.shortCode} — ${itm.name}`,
      sublabel: itm.homeLocationFullPath || undefined,
    })),
  );

  readonly customRestockItemId = signal<string | null>(null);
  customRestockQty: number | null = null;

  readonly activeTab = signal<ActionCenterTab>('alerts');
  readonly activeFilter = signal<ActionCenterAlertFilter>('all');
  readonly coverageWindowDays = signal<number>(30);

  readonly overview = signal<ActionCenterOverviewDto | null>(null);
  readonly isLoading = signal<boolean>(false);

  // Maintenance workspace state
  readonly maintenanceSubTab = signal<'schedules' | 'history'>('schedules');
  readonly dueOnlyFilter = signal<boolean>(false);
  readonly loadingMaintenance = signal<boolean>(false);
  readonly maintenanceSummary = signal<MaintenanceSummaryDto | null>(null);
  readonly showAddScheduleForm = signal<boolean>(false);
  readonly creatingSchedule = signal<boolean>(false);

  newScheduleItemId = '';
  newScheduleTitle = '';
  newScheduleDescription = '';
  newScheduleIntervalValue = 90;
  newScheduleIntervalUnit: MaintenanceIntervalUnit = MaintenanceIntervalUnits.Days;

  readonly completingScheduleId = signal<string | null>(null);
  readonly completingInProgress = signal<boolean>(false);
  completeNotes = '';
  completeCost: number | null = null;

  readonly maintenancePresets: MaintenancePreset[] = [
    {
      label: 'Top-off Battery to 80% (90d)',
      title: 'Top-off Battery to 80%',
      intervalValue: 90,
      intervalUnit: MaintenanceIntervalUnits.Days,
    },
    {
      label: 'Replace Filter (6mo)',
      title: 'Replace Filter',
      intervalValue: 6,
      intervalUnit: MaintenanceIntervalUnits.Months,
    },
    {
      label: 'Descale / Clean (3mo)',
      title: 'Descale & Deep Clean',
      intervalValue: 3,
      intervalUnit: MaintenanceIntervalUnits.Months,
    },
    {
      label: 'Safety Inspection (1yr)',
      title: 'Annual Safety & Wear Inspection',
      intervalValue: 1,
      intervalUnit: MaintenanceIntervalUnits.Years,
    },
  ];

  ngOnInit(): void {
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const tabParam = params.get('tab');
      if (tabParam === 'alerts' || tabParam === 'maintenance') {
        this.activeTab.set(tabParam);
        if (tabParam === 'maintenance') {
          this.loadMaintenanceSummary();
        }
      } else if (tabParam === 'channels' || tabParam === 'history') {
        this.activeTab.set('alerts');
        void this.accountService.openAccountSettingsDialog('notifications');
      }

      const filterParam = params.get('filter');
      if (
        filterParam === 'all' ||
        filterParam === 'out-of-place' ||
        filterParam === 'loans' ||
        filterParam === 'maintenance' ||
        filterParam === 'warranties' ||
        filterParam === 'low-stock'
      ) {
        this.activeFilter.set(filterParam);
      }
    });

    if (this.availableItems().length === 0) {
      this.itemService.getItems().subscribe({
        next: (items) => {
          this.shellCoordinator.allItems.set(items);
          if (!this.newScheduleItemId && items.length > 0) {
            this.newScheduleItemId = items[0].id;
          }
        },
        error: () => {
          // Non-fatal
        },
      });
    } else if (!this.newScheduleItemId) {
      this.newScheduleItemId = this.availableItems()[0]?.id ?? '';
    }

    this.loadOverview();
    if (this.activeTab() === 'maintenance') {
      this.loadMaintenanceSummary();
    }
  }

  setActiveTab(tab: ActionCenterTab): void {
    this.activeTab.set(tab);
    if (tab === 'maintenance') {
      this.loadMaintenanceSummary();
    }

    this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { tab },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  setAlertFilter(filter: ActionCenterAlertFilter): void {
    this.activeTab.set('alerts');
    this.activeFilter.set(filter);
  }

  loadOverview(): void {
    this.isLoading.set(true);
    this.actionCenterService.getOverview(this.coverageWindowDays()).subscribe({
      next: (dto) => {
        this.overview.set(dto);
        this.shellCoordinator.actionCenterOverview.set(dto);
        this.isLoading.set(false);
      },
      error: (err) => {
        this.isLoading.set(false);
        this.snackBar.open(err?.error?.detail || 'Failed to load Action Center alerts.', 'Close', {
          duration: 4000,
        });
      },
    });
  }

  loadMaintenanceSummary(): void {
    this.loadingMaintenance.set(true);
    this.maintenanceService.getSummary(null, this.dueOnlyFilter()).subscribe({
      next: (sum) => {
        this.maintenanceSummary.set(sum);
        this.loadingMaintenance.set(false);
      },
      error: () => {
        this.loadingMaintenance.set(false);
      },
    });
  }

  openNotificationSettings(): void {
    void this.accountService.openAccountSettingsDialog('notifications');
  }

  setCoverageWindow(days: number): void {
    this.coverageWindowDays.set(days);
    this.loadOverview();
  }

  quickReturnItem(itemId: string): void {
    if (!this.offlineQueue.refreshOnlineState()) {
      void this.offlineQueue.enqueue({ kind: 'returnItem', itemId, request: {} });
      this.snackBar.open('Offline: return queued until connection is restored.', 'Close', {
        duration: 3000,
      });
      return;
    }

    this.checkoutLoadoutService.returnItem(itemId, {}).subscribe({
      next: () => {
        this.snackBar.open('Item returned to home bin successfully.', 'Close', { duration: 3000 });
        this.loadOverview();
      },
      error: (err) => {
        if (this.offlineQueue.isNetworkError(err)) {
          void this.offlineQueue.enqueue({ kind: 'returnItem', itemId, request: {} });
          this.snackBar.open('Offline: return queued until connection is restored.', 'Close', {
            duration: 3000,
          });
          return;
        }
        this.snackBar.open(err?.error?.detail || 'Failed to return item.', 'Close', {
          duration: 4000,
        });
      },
    });
  }

  quickCompleteTask(scheduleId: string): void {
    this.maintenanceService.completeTask(scheduleId, {}).subscribe({
      next: () => {
        this.snackBar.open('Maintenance task completed.', 'Close', { duration: 3000 });
        this.loadOverview();
      },
      error: (err) =>
        this.snackBar.open(err?.error?.detail || 'Failed to complete task.', 'Close', {
          duration: 4000,
        }),
    });
  }

  quickRestock(itemId: string, delta = 1): void {
    if (!this.offlineQueue.refreshOnlineState()) {
      void this.offlineQueue.enqueue({
        kind: 'adjustQuantity',
        itemId,
        request: { delta },
      });
      this.snackBar.open(`Offline: queued +${delta} restock.`, 'Close', { duration: 3000 });
      return;
    }

    this.itemService.adjustQuantity(itemId, { delta }).subscribe({
      next: () => {
        this.snackBar.open(`Stock incremented by +${delta}.`, 'Close', { duration: 3000 });
        this.loadOverview();
      },
      error: (err) => {
        if (this.offlineQueue.isNetworkError(err)) {
          void this.offlineQueue.enqueue({
            kind: 'adjustQuantity',
            itemId,
            request: { delta },
          });
          this.snackBar.open(`Offline: queued +${delta} restock.`, 'Close', { duration: 3000 });
          return;
        }
        this.snackBar.open(err?.error?.detail || 'Failed to adjust stock.', 'Close', {
          duration: 4000,
        });
      },
    });
  }

  openSetRestock(itemId: string, currentQty: number): void {
    if (this.customRestockItemId() === itemId) {
      this.customRestockItemId.set(null);
      return;
    }
    this.customRestockItemId.set(itemId);
    this.customRestockQty = currentQty;
  }

  submitSetRestock(itemId: string): void {
    const qty = Number(this.customRestockQty);
    if (Number.isNaN(qty) || qty < 0) {
      return;
    }
    if (!this.offlineQueue.refreshOnlineState()) {
      void this.offlineQueue.enqueue({
        kind: 'adjustQuantity',
        itemId,
        request: { absoluteQuantity: qty },
      });
      this.customRestockItemId.set(null);
      this.snackBar.open(`Offline: queued stock set to ${qty}.`, 'Close', { duration: 3000 });
      return;
    }

    this.itemService.adjustQuantity(itemId, { absoluteQuantity: qty }).subscribe({
      next: () => {
        this.customRestockItemId.set(null);
        this.snackBar.open(`Stock set to ${qty}.`, 'Close', { duration: 3000 });
        this.loadOverview();
      },
      error: (err) => {
        if (this.offlineQueue.isNetworkError(err)) {
          void this.offlineQueue.enqueue({
            kind: 'adjustQuantity',
            itemId,
            request: { absoluteQuantity: qty },
          });
          this.customRestockItemId.set(null);
          this.snackBar.open(`Offline: queued stock set to ${qty}.`, 'Close', { duration: 3000 });
          return;
        }
        this.snackBar.open(err?.error?.detail || 'Failed to update stock.', 'Close', {
          duration: 4000,
        });
      },
    });
  }

  openShoppingListDialog(): void {
    const lowItems = this.overview()?.lowStockItems ?? [];
    this.dialog.open(ShoppingListDialogComponent, {
      width: '640px',
      maxWidth: '96vw',
      autoFocus: 'dialog',
      data: { items: lowItems },
    });
  }

  dismissCoverageAlert(itemId: string, alertType: WarrantyOrReturnAlertType): void {
    this.actionCenterService.dismissCoverageAlert(itemId, alertType).subscribe({
      next: () => {
        this.snackBar.open('Coverage alert dismissed.', 'OK', { duration: 2500 });
        this.loadOverview();
      },
      error: (err) =>
        this.snackBar.open(err?.error?.detail || 'Failed to dismiss alert.', 'Close', {
          duration: 3500,
        }),
    });
  }

  inspectItemById(itemId: string): void {
    this.itemService.getItemById(itemId).subscribe({
      next: (item) => {
        const ref = this.dialog.open<
          ItemDetailDrawerComponent,
          { item: typeof item },
          ItemDetailDrawerAction | undefined
        >(ItemDetailDrawerComponent, {
          panelClass: 'item-detail-drawer-panel',
          position: { right: '0', top: '0' },
          maxWidth: '100vw',
          autoFocus: 'dialog',
          data: { item },
        });

        ref.afterClosed().subscribe((action) => {
          if (!action) {
            return;
          }
          if (action.action === 'mutated') {
            this.loadOverview();
            if (this.activeTab() === 'maintenance') {
              this.loadMaintenanceSummary();
            }
          } else if (action.action === 'selectLocation') {
            void this.router.navigate(['/dashboard'], {
              queryParams: { nodeId: action.locationId },
            });
          } else if (action.action === 'editItem') {
            void this.router.navigate(['/dashboard']).then(() => {
              setTimeout(() => this.shellCoordinator.editItem(action.item), 0);
            });
          } else if (action.action === 'printLabel') {
            this.labelQueueService.enqueueLabels([action.label]);
            void this.router.navigate(['/labels']);
          }
        });
      },
      error: (err) =>
        this.snackBar.open(err?.error?.detail || 'Failed to load item details.', 'Close', {
          duration: 3500,
        }),
    });
  }

  // Maintenance workspace handlers
  toggleDueOnlyFilter(): void {
    this.dueOnlyFilter.update((v) => !v);
    this.loadMaintenanceSummary();
  }

  toggleAddScheduleForm(): void {
    this.showAddScheduleForm.update((v) => !v);
  }

  applyMaintenancePreset(preset: MaintenancePreset): void {
    this.newScheduleTitle = preset.title;
    this.newScheduleIntervalValue = preset.intervalValue;
    this.newScheduleIntervalUnit = preset.intervalUnit;
  }

  saveNewSchedule(): void {
    if (!this.newScheduleItemId) {
      this.snackBar.open('Please select an item.', 'Close', { duration: 3000 });
      return;
    }
    if (!this.newScheduleTitle.trim()) {
      return;
    }

    this.creatingSchedule.set(true);
    const req: CreateMaintenanceScheduleRequest = {
      title: this.newScheduleTitle.trim(),
      description: this.newScheduleDescription.trim() || null,
      intervalValue: this.newScheduleIntervalValue,
      intervalUnit: this.newScheduleIntervalUnit,
    };

    this.maintenanceService.createSchedule(this.newScheduleItemId, req).subscribe({
      next: () => {
        this.snackBar.open('Schedule created successfully!', 'Close', { duration: 3000 });
        this.creatingSchedule.set(false);
        this.showAddScheduleForm.set(false);
        this.newScheduleTitle = '';
        this.newScheduleDescription = '';
        this.loadMaintenanceSummary();
        this.loadOverview();
      },
      error: (err) => {
        this.creatingSchedule.set(false);
        this.snackBar.open(err?.error?.detail || 'Failed to create schedule.', 'Close', {
          duration: 4000,
        });
      },
    });
  }

  toggleCompleteBox(scheduleId: string): void {
    if (this.completingScheduleId() === scheduleId) {
      this.completingScheduleId.set(null);
    } else {
      this.completingScheduleId.set(scheduleId);
      this.completeNotes = '';
      this.completeCost = null;
    }
  }

  submitCompleteTask(scheduleId: string): void {
    this.completingInProgress.set(true);
    const req: CompleteMaintenanceTaskRequest = {
      notes: this.completeNotes.trim() || null,
      cost: this.completeCost,
    };

    this.maintenanceService.completeTask(scheduleId, req).subscribe({
      next: () => {
        this.snackBar.open('Task completion logged!', 'Close', { duration: 3000 });
        this.completingInProgress.set(false);
        this.completingScheduleId.set(null);
        this.loadMaintenanceSummary();
        this.loadOverview();
      },
      error: (err) => {
        this.completingInProgress.set(false);
        this.snackBar.open(err?.error?.detail || 'Failed to log completion.', 'Close', {
          duration: 4000,
        });
      },
    });
  }

  deleteSchedule(schedule: MaintenanceScheduleDto): void {
    this.dialog
      .open<ConfirmDialogComponent, ConfirmDialogData, boolean>(ConfirmDialogComponent, {
        width: '400px',
        data: {
          title: 'Delete Maintenance Schedule',
          message: `Delete schedule "${schedule.title}"?`,
          confirmText: 'Delete',
          isDestructive: true,
        },
      })
      .afterClosed()
      .subscribe((confirmed) => {
        if (!confirmed) {
          return;
        }

        this.maintenanceService.deleteSchedule(schedule.id).subscribe({
          next: () => {
            this.snackBar.open('Schedule deleted.', 'Close', { duration: 3000 });
            this.loadMaintenanceSummary();
            this.loadOverview();
          },
          error: (err) => {
            this.snackBar.open(err?.error?.detail || 'Failed to delete schedule.', 'Close', {
              duration: 4000,
            });
          },
        });
      });
  }

  getDueClass(status: MaintenanceDueStatus): string {
    switch (status) {
      case MaintenanceDueStatuses.Overdue:
        return 'overdue';
      case MaintenanceDueStatuses.DueSoon:
        return 'due-soon';
      case MaintenanceDueStatuses.Paused:
        return 'paused';
      default:
        return 'up-to-date';
    }
  }

  getDueStatusLabel(status: MaintenanceDueStatus): string {
    return MAINTENANCE_DUE_STATUS_LABELS[status] ?? 'Up to Date';
  }

  getIntervalUnitLabel(unit: MaintenanceIntervalUnit): string {
    return MAINTENANCE_INTERVAL_LABELS[unit] ?? 'Days';
  }

  formatDaysRemaining(days: number): string {
    if (days < 0) return `${Math.abs(days)}d overdue`;
    if (days === 0) return 'due today';
    return `in ${days}d`;
  }
}
