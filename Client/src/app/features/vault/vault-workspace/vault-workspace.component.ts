import { CurrencyPipe } from '@angular/common';
import {
  Component,
  DestroyRef,
  OnInit,
  computed,
  effect,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatChipsModule } from '@angular/material/chips';
import { MatDialog } from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatPaginator, MatPaginatorModule } from '@angular/material/paginator';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatSort, MatSortModule } from '@angular/material/sort';
import { MatTableDataSource, MatTableModule } from '@angular/material/table';
import { MatTabsModule } from '@angular/material/tabs';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute } from '@angular/router';
import { CategoryDto } from '../../../core/models/category.models';
import {
  InsuranceClaimFilterParams,
  InsuranceClaimItemDto,
  InsuranceClaimPreviewDto,
} from '../../../core/models/insurance.models';
import {
  CsvImportRequest,
  ImportResultDto,
  ImportRowAction,
  ImportRowActions,
  ImportRowPreviewDto,
  JsonImportRequest,
  PortabilityEntityType,
  PortabilityEntityTypes,
} from '../../../core/models/intake-portability.models';
import { LocationNodeDto } from '../../../core/models/location.models';
import { CategoryService } from '../../../core/services/category/category.service';
import { InsuranceService } from '../../../core/services/insurance/insurance.service';
import { IntakePortabilityService } from '../../../core/services/intake-portability/intake-portability.service';
import { LocationService } from '../../../core/services/location/location.service';
import { ShellCoordinatorService } from '../../../core/services/shell/shell-coordinator.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { CategoryManagerDialogComponent } from '../../dashboard/category-manager-dialog/category-manager-dialog.component';
import {
  SearchableSelectComponent,
  SearchableSelectOption,
} from '../../../shared/components/searchable-select/searchable-select.component';

export type VaultSection = 'insurance' | 'portability';

interface TargetFieldDef {
  key: string;
  label: string;
  required?: boolean;
}

const ITEM_TARGET_FIELDS: TargetFieldDef[] = [
  { key: 'Name', label: 'Item Name', required: true },
  { key: 'ShortCode', label: 'Item Short Code' },
  { key: 'HomeLocationShortCode', label: 'Home Location Code' },
  { key: 'CategoryName', label: 'Category' },
  { key: 'ItemType', label: 'Item Archetype' },
  { key: 'CurrentQuantity', label: 'Quantity' },
  { key: 'Unit', label: 'Unit' },
  { key: 'Brand', label: 'Brand' },
  { key: 'ModelNumber', label: 'Model #' },
  { key: 'SerialNumber', label: 'Serial #' },
  { key: 'BarcodeNumber', label: 'Retail Barcode (UPC)' },
  { key: 'PurchasePrice', label: 'Purchase Price' },
  { key: 'Tags', label: 'Tags' },
  { key: 'Description', label: 'Description / Notes' },
];

const LOCATION_TARGET_FIELDS: TargetFieldDef[] = [
  { key: 'Name', label: 'Location Name', required: true },
  { key: 'ShortCode', label: 'Short Code' },
  { key: 'ParentShortCode', label: 'Parent Short Code' },
  { key: 'NodeType', label: 'Node Type' },
  { key: 'ContainerStyle', label: 'Container Style' },
  { key: 'ColorLabel', label: 'Color Label' },
  { key: 'Description', label: 'Description' },
];

const CATEGORY_TARGET_FIELDS: TargetFieldDef[] = [
  { key: 'Name', label: 'Category Name', required: true },
  { key: 'Description', label: 'Description' },
  { key: 'Icon', label: 'Icon' },
];

/** Dedicated workspace for Insurance Claim Valuations and Data Portability (CSV & JSON). */
@Component({
  imports: [
    FormsModule,
    CurrencyPipe,
    MatFormFieldModule,
    MatInputModule,
    MatButtonModule,
    MatCardModule,
    MatIconModule,
    MatSelectModule,
    MatCheckboxModule,
    MatChipsModule,
    MatDividerModule,
    MatTabsModule,
    MatTableModule,
    MatSortModule,
    MatPaginatorModule,
    MatTooltipModule,
    MatProgressBarModule,
    MatProgressSpinnerModule,
    SearchableSelectComponent,
  ],
  selector: 'app-vault-workspace',
  templateUrl: './vault-workspace.component.html',
  styleUrl: './vault-workspace.component.scss',
})
export class VaultWorkspaceComponent implements OnInit {
  private readonly insuranceService = inject(InsuranceService);
  private readonly intakeService = inject(IntakePortabilityService);
  private readonly locationService = inject(LocationService);
  private readonly categoryService = inject(CategoryService);
  private readonly shellCoordinator = inject(ShellCoordinatorService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  private readonly authService = inject(AuthService);

  readonly isAdmin = computed(() => Boolean(this.authService.currentUser()?.isAdmin));

  protected readonly PortabilityEntityTypes = PortabilityEntityTypes;
  protected readonly ImportRowActions = ImportRowActions;

  readonly activeSection = signal<VaultSection>('insurance');
  readonly availableLocations = signal<LocationNodeDto[]>([]);
  readonly availableCategories = signal<CategoryDto[]>([]);

  protected readonly locationOptions = computed<SearchableSelectOption<string | null>[]>(() => [
    { value: null, label: 'All Household Locations' },
    ...this.availableLocations().map((loc) => ({
      value: loc.id,
      label: `${loc.shortCode} — ${loc.name}`,
      sublabel: loc.fullPath,
    })),
  ]);

  protected readonly categoryOptions = computed<SearchableSelectOption<string | null>[]>(() => [
    { value: null, label: 'All Categories' },
    ...this.availableCategories().map((cat) => ({
      value: cat.id,
      label: cat.name,
    })),
  ]);

  // Insurance Vault State
  protected readonly loading = signal<boolean>(false);
  protected readonly exporting = signal<boolean>(false);
  protected readonly preview = signal<InsuranceClaimPreviewDto | null>(null);

  protected selectedLocationId: string | null = null;
  protected selectedCategoryId: string | null = null;

  protected readonly vaultDisplayedColumns = [
    'shortCode',
    'name',
    'locationFullPath',
    'brand',
    'serialNumber',
    'quantity',
    'effectiveClaimValue',
    'attachments',
  ] as const;

  protected readonly previewDisplayedColumns = [
    'rowNumber',
    'action',
    'identifier',
    'name',
    'message',
  ] as const;

  protected readonly vaultSort = viewChild<MatSort>('vaultSort');
  protected readonly vaultPaginator = viewChild<MatPaginator>('vaultPaginator');
  protected readonly previewSort = viewChild<MatSort>('previewSort');
  protected readonly previewPaginator = viewChild<MatPaginator>('previewPaginator');

  protected readonly vaultDataSource = new MatTableDataSource<InsuranceClaimItemDto>([]);
  protected readonly previewDataSource = new MatTableDataSource<ImportRowPreviewDto>([]);

  constructor() {
    this.vaultDataSource.sortingDataAccessor = (item, property) => {
      switch (property) {
        case 'brand':
          return `${item.brand ?? ''} ${item.modelNumber ?? ''}`.trim().toLowerCase();
        case 'attachments':
          return item.photoCount + item.receiptAndDocCount;
        default: {
          const val = (item as unknown as Record<string, unknown>)[property];
          return typeof val === 'string' ? val.toLowerCase() : ((val as number) ?? 0);
        }
      }
    };

    effect(() => {
      this.vaultDataSource.data = this.preview()?.items ?? [];
      this.vaultDataSource.sort = this.vaultSort() ?? null;
      this.vaultDataSource.paginator = this.vaultPaginator() ?? null;
    });

    effect(() => {
      this.previewDataSource.data = this.previewResult()?.rows ?? [];
      this.previewDataSource.sort = this.previewSort() ?? null;
      this.previewDataSource.paginator = this.previewPaginator() ?? null;
    });
  }
  protected minValue: number | null = null;
  protected includeSubtree = true;
  protected includeArchived = false;
  protected includeAttachments = true;

  // Data Portability State
  protected readonly isLoading = signal<boolean>(false);
  protected readonly hasImported = signal<boolean>(false);
  protected readonly importFormat = signal<'csv' | 'json' | 'zip'>('csv');
  protected readonly selectedEntityType = signal<PortabilityEntityType>(
    PortabilityEntityTypes.Items,
  );
  protected readonly updateExisting = signal<boolean>(true);
  protected readonly selectedFileName = signal<string | null>(null);
  protected readonly selectedZipFile = signal<File | null>(null);
  protected readonly rawContent = signal<string>('');
  protected readonly detectedHeaders = signal<string[]>([]);
  protected readonly columnMapping = signal<Record<string, string>>({});
  protected readonly previewResult = signal<ImportResultDto | null>(null);

  protected readonly activeTargetFields = computed(() => {
    switch (this.selectedEntityType()) {
      case PortabilityEntityTypes.Locations:
        return LOCATION_TARGET_FIELDS;
      case PortabilityEntityTypes.Categories:
        return CATEGORY_TARGET_FIELDS;
      default:
        return ITEM_TARGET_FIELDS;
    }
  });

  protected readonly hasContent = computed(() =>
    this.importFormat() === 'zip'
      ? this.selectedZipFile() !== null
      : this.rawContent().trim().length > 0,
  );

  protected readonly canCommit = computed(() => {
    const res = this.previewResult();
    return res !== null && res.dryRun && res.errorCount === 0 && res.totalRowsProcessed > 0;
  });

  ngOnInit(): void {
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const tab = params.get('tab');
      if (tab === 'portability') {
        this.activeSection.set('portability');
      } else if (tab === 'insurance') {
        this.activeSection.set('insurance');
      }
    });

    this.loadReferenceData();
    this.loadPreview();
  }

  setSection(section: VaultSection): void {
    this.activeSection.set(section);
  }

  openCategoryManager(): void {
    const ref = this.dialog.open(CategoryManagerDialogComponent, {
      width: '680px',
      maxWidth: '95vw',
      autoFocus: 'dialog',
    });

    ref.afterClosed().subscribe(() => {
      this.categoryService.getCategories().subscribe({
        next: (cats) => this.availableCategories.set(cats),
      });
      this.shellCoordinator.requestRefresh();
    });
  }

  loadPreview(): void {
    this.loading.set(true);

    const params: InsuranceClaimFilterParams = {
      locationId: this.selectedLocationId,
      includeSubtree: this.includeSubtree,
      categoryId: this.selectedCategoryId,
      minValue: this.minValue,
      includeArchived: this.includeArchived,
      includeAttachments: this.includeAttachments,
    };

    this.insuranceService.getPreview(params).subscribe({
      next: (res) => {
        this.preview.set(res);
        this.loading.set(false);
      },
      error: (err) => {
        this.loading.set(false);
        this.snackBar.open(err?.error?.detail || 'Failed to load claim preview.', 'Close', {
          duration: 4000,
        });
      },
    });
  }

  downloadZip(): void {
    this.exporting.set(true);

    const params: InsuranceClaimFilterParams = {
      locationId: this.selectedLocationId,
      includeSubtree: this.includeSubtree,
      categoryId: this.selectedCategoryId,
      minValue: this.minValue,
      includeArchived: this.includeArchived,
      includeAttachments: this.includeAttachments,
    };

    this.insuranceService.exportZip(params).subscribe({
      next: (blob) => {
        this.exporting.set(false);
        const blobUrl = window.URL.createObjectURL(blob);
        const link = document.createElement('a');
        link.href = blobUrl;
        link.download = `WhereHouse_Insurance_Claim_${new Date().toISOString().slice(0, 10)}.zip`;
        link.click();
        window.URL.revokeObjectURL(blobUrl);
        this.snackBar.open('Insurance claim ZIP downloaded successfully!', 'Close', {
          duration: 3500,
        });
      },
      error: (err) => {
        this.exporting.set(false);
        this.snackBar.open(
          err?.error?.detail || 'Failed to export insurance claim package.',
          'Close',
          {
            duration: 4000,
          },
        );
      },
    });
  }

  onFormatChange(format: 'csv' | 'json' | 'zip'): void {
    this.importFormat.set(format);
    this.selectedZipFile.set(null);
    this.selectedFileName.set(null);
    this.previewResult.set(null);
  }

  onEntityTypeChange(entityType: PortabilityEntityType): void {
    this.selectedEntityType.set(entityType);
    this.previewResult.set(null);
    this.autoMatchColumns(this.detectedHeaders());
  }

  onRawContentChange(event: Event): void {
    const text = (event.target as HTMLTextAreaElement).value;
    this.rawContent.set(text);
    this.previewResult.set(null);
    if (this.importFormat() === 'csv') {
      this.parseCsvHeaders(text);
    }
  }

  onFileSelected(event: Event): void {
    const target = event.target as HTMLInputElement;
    const file = target.files?.[0];
    if (!file) {
      return;
    }

    this.selectedFileName.set(file.name);
    this.previewResult.set(null);

    if (this.importFormat() === 'zip') {
      this.selectedZipFile.set(file);
      return;
    }

    this.selectedZipFile.set(null);
    const reader = new FileReader();
    reader.onload = () => {
      const text = reader.result as string;
      this.rawContent.set(text);
      this.previewResult.set(null);
      if (this.importFormat() === 'csv') {
        this.parseCsvHeaders(text);
      }
    };
    reader.readAsText(file);
  }

  onMapColumn(targetKey: string, csvHeader: string): void {
    this.columnMapping.update((current) => {
      const updated = { ...current };
      if (!csvHeader) {
        delete updated[targetKey];
      } else {
        updated[targetKey] = csvHeader;
      }
      return updated;
    });
  }

  onExportFullZip(): void {
    this.isLoading.set(true);
    this.intakeService.exportFullBackupZip().subscribe({
      next: (blob) => {
        this.isLoading.set(false);
        const url = window.URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `wherehouse-full-backup-${new Date().toISOString().slice(0, 10)}.zip`;
        document.body.appendChild(a);
        a.click();
        document.body.removeChild(a);
        window.URL.revokeObjectURL(url);
        this.snackBar.open('Full backup ZIP exported successfully.', 'OK', { duration: 3000 });
      },
      error: () => {
        this.isLoading.set(false);
        this.snackBar.open('Failed to export full backup ZIP.', 'Dismiss', { duration: 3000 });
      },
    });
  }

  onExportJson(): void {
    this.isLoading.set(true);
    this.intakeService.exportJsonBundle().subscribe({
      next: (bundle) => {
        this.isLoading.set(false);
        const json = JSON.stringify(bundle, null, 2);
        this.downloadFile(
          json,
          `wherehouse-backup-${new Date().toISOString().slice(0, 10)}.json`,
          'application/json',
        );
        this.snackBar.open('JSON backup exported successfully.', 'OK', { duration: 3000 });
      },
      error: () => {
        this.isLoading.set(false);
        this.snackBar.open('Failed to export JSON bundle.', 'Dismiss', { duration: 3000 });
      },
    });
  }

  onExportCsv(entityType: PortabilityEntityType): void {
    this.isLoading.set(true);
    const entityName =
      entityType === PortabilityEntityTypes.Items
        ? 'items'
        : entityType === PortabilityEntityTypes.Locations
          ? 'locations'
          : 'categories';

    this.intakeService.exportCsv(entityType).subscribe({
      next: (csv) => {
        this.isLoading.set(false);
        this.downloadFile(
          csv,
          `wherehouse-${entityName}-${new Date().toISOString().slice(0, 10)}.csv`,
          'text/csv;charset=utf-8;',
        );
        this.snackBar.open(`Exported ${entityName} CSV successfully.`, 'OK', { duration: 3000 });
      },
      error: () => {
        this.isLoading.set(false);
        this.snackBar.open(`Failed to export ${entityName} CSV.`, 'Dismiss', { duration: 3000 });
      },
    });
  }

  onRunDryRun(): void {
    this.executeImport(true);
  }

  onCommitImport(): void {
    this.executeImport(false);
  }

  getActionLabel(action: ImportRowAction): string {
    switch (action) {
      case ImportRowActions.Create:
        return 'Create';
      case ImportRowActions.Update:
        return 'Update';
      case ImportRowActions.Skip:
        return 'Skip';
      case ImportRowActions.Error:
        return 'Error';
      default:
        return 'Unknown';
    }
  }

  getActionClass(action: ImportRowAction): string {
    switch (action) {
      case ImportRowActions.Create:
        return 'action-create';
      case ImportRowActions.Update:
        return 'action-update';
      case ImportRowActions.Skip:
        return 'action-skip';
      case ImportRowActions.Error:
        return 'action-error';
      default:
        return '';
    }
  }

  private loadReferenceData(): void {
    this.locationService.getLocations({ includeAllDepths: true }).subscribe({
      next: (locs) => this.availableLocations.set(locs),
    });
    this.categoryService.getCategories().subscribe({
      next: (cats) => this.availableCategories.set(cats),
    });
  }

  private parseCsvHeaders(csv: string): void {
    const firstLine = csv.split(/\r\n|\n|\r/)[0];
    if (!firstLine) {
      this.detectedHeaders.set([]);
      return;
    }

    const headers = firstLine
      .split(',')
      .map((h) => h.replace(/^["']|["']$/g, '').trim())
      .filter((h) => h.length > 0);

    this.detectedHeaders.set(headers);
    this.autoMatchColumns(headers);
  }

  private autoMatchColumns(headers: string[]): void {
    const mapping: Record<string, string> = {};
    const targets = this.activeTargetFields();

    for (const target of targets) {
      const normalizedTarget = target.key.toLowerCase().replace(/[^a-z]/g, '');
      const match = headers.find((h) => {
        const normHeader = h.toLowerCase().replace(/[^a-z]/g, '');
        return normHeader === normalizedTarget;
      });
      if (match) {
        mapping[target.key] = match;
      }
    }

    this.columnMapping.set(mapping);
  }

  private executeImport(dryRun: boolean): void {
    if (this.importFormat() === 'zip') {
      const zipFile = this.selectedZipFile();
      if (!zipFile) {
        return;
      }

      this.isLoading.set(true);
      this.intakeService.importFullBackupZip(zipFile, dryRun, this.updateExisting()).subscribe({
        next: (res) => this.handleImportResult(res, dryRun),
        error: (err) => this.handleImportError(err),
      });
      return;
    }

    const content = this.rawContent().trim();
    if (!content) {
      return;
    }

    this.isLoading.set(true);

    if (this.importFormat() === 'json') {
      const req: JsonImportRequest = {
        jsonContent: content,
        dryRun,
        updateExisting: this.updateExisting(),
      };

      this.intakeService.importJsonBundle(req).subscribe({
        next: (res) => this.handleImportResult(res, dryRun),
        error: (err) => this.handleImportError(err),
      });
    } else {
      const req: CsvImportRequest = {
        entityType: this.selectedEntityType(),
        csvContent: content,
        dryRun,
        updateExisting: this.updateExisting(),
        columnMapping: Object.keys(this.columnMapping()).length > 0 ? this.columnMapping() : null,
      };

      this.intakeService.importCsv(req).subscribe({
        next: (res) => this.handleImportResult(res, dryRun),
        error: (err) => this.handleImportError(err),
      });
    }
  }

  private handleImportResult(res: ImportResultDto, dryRun: boolean): void {
    this.isLoading.set(false);
    this.previewResult.set(res);

    if (!dryRun) {
      this.hasImported.set(true);
      this.shellCoordinator.requestRefresh();
      this.loadPreview();
      this.snackBar.open(
        `Import committed: ${res.createdCount} created, ${res.updatedCount} updated.`,
        'OK',
        { duration: 4000 },
      );
    } else if (res.errorCount > 0) {
      this.snackBar.open(
        `Dry run completed with ${res.errorCount} error(s). Review table below.`,
        'Dismiss',
        { duration: 4000 },
      );
    } else {
      this.snackBar.open(
        `Dry run valid: ${res.createdCount} to create, ${res.updatedCount} to update.`,
        'Ready to Commit',
        { duration: 3000 },
      );
    }
  }

  private handleImportError(err: { error?: { detail?: string; title?: string } }): void {
    this.isLoading.set(false);
    const msg = err?.error?.detail || err?.error?.title || 'Import request failed.';
    this.snackBar.open(msg, 'Dismiss', { duration: 4000 });
  }

  private downloadFile(data: string, fileName: string, mimeType: string): void {
    const blob = new Blob([data], { type: mimeType });
    const url = window.URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = fileName;
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
    window.URL.revokeObjectURL(url);
  }
}
