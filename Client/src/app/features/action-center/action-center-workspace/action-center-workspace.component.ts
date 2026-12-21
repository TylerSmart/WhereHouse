import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatChipsModule } from '@angular/material/chips';
import { MatDividerModule } from '@angular/material/divider';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ActionCenterOverviewDto } from '../../../core/models/action-center.models';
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
import { MaintenanceService } from '../../../core/services/maintenance/maintenance.service';
import { ShellCoordinatorService } from '../../../core/services/shell/shell-coordinator.service';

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
    MatIconModule,
    MatSelectModule,
    MatChipsModule,
    MatCheckboxModule,
    MatSlideToggleModule,
    MatDividerModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
  ],
})
export class ActionCenterWorkspaceComponent implements OnInit {
  private readonly actionCenterService = inject(ActionCenterService);
  private readonly accountService = inject(AccountService);
  private readonly checkoutLoadoutService = inject(CheckoutLoadoutService);
  private readonly maintenanceService = inject(MaintenanceService);
  private readonly itemService = inject(ItemService);
  private readonly shellCoordinator = inject(ShellCoordinatorService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly availableItems = computed(() => this.shellCoordinator.allItems());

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
    this.checkoutLoadoutService.returnItem(itemId, {}).subscribe({
      next: () => {
        this.snackBar.open('Item returned to home bin successfully.', 'Close', { duration: 3000 });
        this.loadOverview();
      },
      error: (err) =>
        this.snackBar.open(err?.error?.detail || 'Failed to return item.', 'Close', {
          duration: 4000,
        }),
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

  quickRestock(itemId: string): void {
    this.itemService.adjustQuantity(itemId, { delta: 1 }).subscribe({
      next: () => {
        this.snackBar.open('Stock incremented by +1.', 'Close', { duration: 3000 });
        this.loadOverview();
      },
      error: (err) =>
        this.snackBar.open(err?.error?.detail || 'Failed to adjust stock.', 'Close', {
          duration: 4000,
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
