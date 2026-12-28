import { Service, computed, signal } from '@angular/core';
import { Subject } from 'rxjs';
import { ActionCenterOverviewDto } from '../../models/action-center.models';
import { CategoryDto } from '../../models/category.models';
import { ItemDto } from '../../models/item.models';
import { LocationNodeDto, LocationNodeType } from '../../models/location.models';
import { PrintableLabelItem } from '../../models/qrcode.models';

/** Shared UI coordination state and cross-route shell command streams. */
@Service()
export class ShellCoordinatorService {
  readonly activeLocationId = signal<string | null>(null);
  readonly sidebarOpen = signal<boolean>(
    typeof window !== 'undefined' ? window.innerWidth > 768 : true,
  );
  readonly allLocations = signal<LocationNodeDto[]>([]);
  readonly allCategories = signal<CategoryDto[]>([]);
  readonly allItems = signal<ItemDto[]>([]);
  readonly actionCenterOverview = signal<ActionCenterOverviewDto | null>(null);
  readonly actionCenterAlertCount = computed(
    () => this.actionCenterOverview()?.totalAlertsCount ?? 0,
  );

  readonly refreshRequested$ = new Subject<void>();
  readonly selectLocationRequested$ = new Subject<string>();
  readonly viewItemRequested$ = new Subject<ItemDto>();
  readonly editItemRequested$ = new Subject<ItemDto>();
  readonly openItemAttachmentsRequested$ = new Subject<ItemDto>();
  readonly printLabelsRequested$ = new Subject<PrintableLabelItem[]>();
  readonly openSmartSearchRequested$ = new Subject<string>();
  readonly openScannerRequested$ = new Subject<string | undefined>();
  readonly openRapidIntakeRequested$ = new Subject<string | undefined>();
  readonly openLoadoutsRequested$ = new Subject<'cart' | 'loadouts'>();
  readonly openActionCenterRequested$ = new Subject<void>();
  readonly openLabelGeneratorRequested$ = new Subject<void>();
  readonly openCategoryManagerRequested$ = new Subject<void>();
  readonly openDeclutterGraveyardRequested$ = new Subject<void>();
  readonly openMaintenanceRequested$ = new Subject<void>();
  readonly openInsuranceExportRequested$ = new Subject<void>();
  readonly openImportExportRequested$ = new Subject<void>();
  readonly openCreateLocationRequested$ = new Subject<LocationNodeType>();
  readonly openCreateItemRequested$ = new Subject<void>();

  toggleSidebar(): void {
    this.sidebarOpen.update((open) => !open);
  }

  setSidebarOpen(open: boolean): void {
    this.sidebarOpen.set(open);
  }

  requestRefresh(): void {
    this.refreshRequested$.next();
  }

  selectLocation(locationId: string): void {
    this.activeLocationId.set(locationId);
    this.selectLocationRequested$.next(locationId);
  }

  viewItem(item: ItemDto): void {
    this.viewItemRequested$.next(item);
  }

  editItem(item: ItemDto): void {
    this.editItemRequested$.next(item);
  }

  openItemAttachments(item: ItemDto): void {
    this.openItemAttachmentsRequested$.next(item);
  }

  printLabels(labels: PrintableLabelItem[]): void {
    this.printLabelsRequested$.next(labels);
  }

  openSmartSearch(initialQuery = ''): void {
    this.openSmartSearchRequested$.next(initialQuery);
  }

  openScanner(initialCode?: string): void {
    this.openScannerRequested$.next(initialCode);
  }

  openRapidIntake(initialLocationId?: string): void {
    this.openRapidIntakeRequested$.next(initialLocationId);
  }

  openLoadouts(tab: 'cart' | 'loadouts' = 'loadouts'): void {
    this.openLoadoutsRequested$.next(tab);
  }

  openActionCenter(): void {
    this.openActionCenterRequested$.next();
  }

  openLabelGenerator(): void {
    this.openLabelGeneratorRequested$.next();
  }

  openCategoryManager(): void {
    this.openCategoryManagerRequested$.next();
  }

  openDeclutterGraveyard(): void {
    this.openDeclutterGraveyardRequested$.next();
  }

  openMaintenance(): void {
    this.openMaintenanceRequested$.next();
  }

  openInsuranceExport(): void {
    this.openInsuranceExportRequested$.next();
  }

  openImportExport(): void {
    this.openImportExportRequested$.next();
  }

  openCreateLocation(nodeType: LocationNodeType): void {
    this.openCreateLocationRequested$.next(nodeType);
  }

  openCreateItem(): void {
    this.openCreateItemRequested$.next();
  }
}
