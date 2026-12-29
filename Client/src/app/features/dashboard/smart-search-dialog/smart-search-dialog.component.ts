import { CurrencyPipe, DatePipe } from '@angular/common';
import {
  Component,
  DestroyRef,
  ElementRef,
  OnInit,
  afterNextRender,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { MatBadgeModule } from '@angular/material/badge';
import { MatButtonModule } from '@angular/material/button';
import { MatChipsModule } from '@angular/material/chips';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatExpansionModule } from '@angular/material/expansion';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatListModule } from '@angular/material/list';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Router } from '@angular/router';
import { Subject, debounceTime } from 'rxjs';
import { UserSummaryDto } from '../../../core/models/auth.models';
import { CategoryAttributeTemplateDto, CategoryDto } from '../../../core/models/category.models';
import { DISPOSITION_REASON_LABELS, ItemDto } from '../../../core/models/item.models';
import { LocationNodeDto } from '../../../core/models/location.models';
import { SmartSearchParams, SmartSearchResponseDto } from '../../../core/models/search.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { AttachmentService } from '../../../core/services/attachment/attachment.service';
import { LifecycleService } from '../../../core/services/lifecycle/lifecycle.service';
import { SearchService } from '../../../core/services/search/search.service';
import { ShellCoordinatorService } from '../../../core/services/shell/shell-coordinator.service';
import { AuthImageComponent } from '../../../shared/components/auth-image/auth-image.component';
import {
  SearchableSelectComponent,
  SearchableSelectOption,
} from '../../../shared/components/searchable-select/searchable-select.component';

export interface SmartSearchDialogData {
  availableLocations: LocationNodeDto[];
  availableCategories: CategoryDto[];
  initialQuery?: string;
}

export type SmartSearchResultAction =
  | { action: 'selectLocation'; locationId: string }
  | { action: 'viewItem'; item: ItemDto }
  | { action: 'editItem'; item: ItemDto }
  | { action: 'openAttachments'; item: ItemDto };

export interface QuickActionEntry {
  id: 'add-item' | 'scan-qr' | 'rapid-intake' | 'action-center' | 'print-labels';
  title: string;
  subtitle: string;
  icon: string;
  keywords: string;
}

const QUICK_ACTIONS: readonly QuickActionEntry[] = [
  {
    id: 'add-item',
    title: 'Add Inventory Item',
    subtitle: 'Create a new tracked item or tool',
    icon: 'add_box',
    keywords: 'add item create new inventory product',
  },
  {
    id: 'scan-qr',
    title: 'Scan QR / Barcode',
    subtitle: 'Open camera or code scanner to jump to a bin or item',
    icon: 'qr_code_scanner',
    keywords: 'scan qr barcode camera lookup',
  },
  {
    id: 'rapid-intake',
    title: 'Rapid Intake Mode',
    subtitle: 'Batch-add multiple items into a container',
    icon: 'bolt',
    keywords: 'rapid intake batch bulk add bin',
  },
  {
    id: 'action-center',
    title: 'Action Center',
    subtitle: 'Review out-of-place items, loans, warranties, and maintenance',
    icon: 'notifications_active',
    keywords: 'action center alerts loans warranties maintenance low stock',
  },
  {
    id: 'print-labels',
    title: 'Print Labels',
    subtitle: 'Generate QR and barcode sticker sheets',
    icon: 'qr_code_2',
    keywords: 'print labels stickers qr codes',
  },
];

type NavigableEntry =
  | { kind: 'action'; key: string; action: QuickActionEntry }
  | { kind: 'loc'; key: string; id: string }
  | { kind: 'item'; key: string; item: ItemDto };

/** Spotlight smart search & deep inventory filter dialog for WhereHouse. */
@Component({
  imports: [
    CurrencyPipe,
    DatePipe,
    FormsModule,
    MatFormFieldModule,
    MatInputModule,
    MatButtonModule,
    MatBadgeModule,
    MatIconModule,
    MatListModule,
    MatSelectModule,
    MatChipsModule,
    MatDividerModule,
    MatExpansionModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
    AuthImageComponent,
    SearchableSelectComponent,
  ],
  selector: 'app-smart-search-dialog',
  templateUrl: './smart-search-dialog.component.html',
  styleUrl: './smart-search-dialog.component.scss',
})
export class SmartSearchDialogComponent implements OnInit {
  private readonly hostRef = inject(ElementRef<HTMLElement>);
  private readonly searchInput = viewChild<ElementRef<HTMLInputElement>>('searchInput');
  protected readonly data = inject<SmartSearchDialogData>(MAT_DIALOG_DATA);
  protected readonly dialogRef = inject(MatDialogRef<SmartSearchDialogComponent>);
  private readonly searchService = inject(SearchService);
  private readonly attachmentService = inject(AttachmentService);
  private readonly lifecycleService = inject(LifecycleService);
  private readonly authService = inject(AuthService);
  private readonly shellCoordinator = inject(ShellCoordinatorService);
  private readonly router = inject(Router);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);

  private readonly liveSearchTrigger$ = new Subject<void>();

  protected readonly dispositionReasonLabels = DISPOSITION_REASON_LABELS;
  protected readonly query = signal<string>(this.data.initialQuery ?? '');
  protected readonly filtersOpen = signal<boolean>(false);
  protected readonly locationId = signal<string | null>(null);
  protected readonly categoryId = signal<string | null>(null);
  protected readonly ownerUserId = signal<string | null>(null);
  protected readonly householdUsers = signal<UserSummaryDto[]>([]);
  protected readonly selectedAttributeName = signal<string | null>(null);
  protected readonly attributeValue = signal<string>('');
  protected readonly attributeMinNumber = signal<number | null>(null);
  protected readonly attributeMaxNumber = signal<number | null>(null);
  protected readonly outOfPlaceOnly = signal<boolean>(false);
  protected readonly lowStockOnly = signal<boolean>(false);
  protected readonly includeArchived = signal<boolean>(true);
  protected readonly includeAttachmentText = signal<boolean>(true);
  protected readonly graveyardExpanded = signal<boolean>(false);

  protected readonly loading = signal<boolean>(false);
  protected readonly results = signal<SmartSearchResponseDto | null>(null);
  protected readonly activeResultIndex = signal<number>(0);

  private lastExecutedQuery: string | null = null;
  private searchRequestSeq = 0;

  protected readonly filteredQuickActions = computed<readonly QuickActionEntry[]>(() => {
    const q = this.query().trim().toLowerCase();
    if (!q) {
      return QUICK_ACTIONS;
    }
    return QUICK_ACTIONS.filter(
      (a) =>
        a.title.toLowerCase().includes(q) ||
        a.subtitle.toLowerCase().includes(q) ||
        a.keywords.includes(q),
    );
  });

  protected readonly flatNavigableResults = computed<NavigableEntry[]>(() => {
    const res = this.results();
    const list: NavigableEntry[] = this.filteredQuickActions().map((action) => ({
      kind: 'action' as const,
      key: `action:${action.id}`,
      action,
    }));

    if (res) {
      for (const loc of res.locations) {
        list.push({ kind: 'loc', key: `loc:${loc.id}`, id: loc.id });
      }
      for (const item of res.activeItems) {
        list.push({ kind: 'item', key: `item:${item.id}`, item });
      }
    }
    return list;
  });

  protected readonly availableAttributeTemplates = computed<CategoryAttributeTemplateDto[]>(() => {
    const catId = this.categoryId();
    if (!catId) return [];
    const cat = this.data.availableCategories.find((c) => c.id === catId);
    return cat?.attributeTemplates ?? [];
  });

  protected readonly locationOptions = computed<SearchableSelectOption<string | null>[]>(() => [
    { value: null, label: 'All Locations' },
    ...this.data.availableLocations.map((loc) => ({
      value: loc.id,
      label: loc.fullPath,
      sublabel: loc.shortCode,
    })),
  ]);

  protected readonly categoryOptions = computed<SearchableSelectOption<string | null>[]>(() => [
    { value: null, label: 'All Categories' },
    ...this.data.availableCategories.map((cat) => ({
      value: cat.id,
      label: cat.name,
    })),
  ]);

  protected readonly isNumericAttributeSelected = computed<boolean>(() => {
    const attrName = this.selectedAttributeName();
    if (!attrName) return false;
    const tmpl = this.availableAttributeTemplates().find((t) => t.name === attrName);
    return tmpl?.fieldType === 1;
  });

  protected readonly activeFilterCount = computed<number>(() => {
    let count = 0;
    if (this.locationId()) count++;
    if (this.categoryId()) count++;
    if (this.ownerUserId()) count++;
    if (this.selectedAttributeName()) count++;
    if (this.outOfPlaceOnly()) count++;
    if (this.lowStockOnly()) count++;
    if (!this.includeArchived()) count++;
    if (!this.includeAttachmentText()) count++;
    return count;
  });

  constructor() {
    afterNextRender(() => {
      this.searchInput()?.nativeElement.focus();
    });

    this.liveSearchTrigger$
      .pipe(debounceTime(220), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        this.executeSearch();
      });
  }

  ngOnInit(): void {
    this.authService.getUsers().subscribe({
      next: (users) => this.householdUsers.set(users),
      error: (err) => console.error('Failed to load household users', err),
    });
    this.executeSearch();
  }

  onQueryChanged(value: string): void {
    this.query.set(value);
    this.activeResultIndex.set(0);
    this.liveSearchTrigger$.next();
  }

  onSearchInputKeydown(event: KeyboardEvent): void {
    const entries = this.flatNavigableResults();
    const total = entries.length;
    if (event.key === 'ArrowDown' && total > 0) {
      event.preventDefault();
      this.activeResultIndex.update((idx) => (idx + 1) % total);
      this.scrollActiveIntoView();
      return;
    }
    if (event.key === 'ArrowUp' && total > 0) {
      event.preventDefault();
      this.activeResultIndex.update((idx) => (idx <= 0 ? total - 1 : idx - 1));
      this.scrollActiveIntoView();
      return;
    }
    if (event.key === 'Enter') {
      const idx = this.activeResultIndex();
      const target = idx >= 0 && idx < entries.length ? entries[idx] : null;
      if (target?.kind === 'action') {
        event.preventDefault();
        this.triggerQuickAction(target.action);
        return;
      }

      const resultsFresh = !this.loading() && this.lastExecutedQuery === this.query().trim();
      if (!resultsFresh) {
        event.preventDefault();
        this.executeSearch();
        return;
      }

      if (target) {
        event.preventDefault();
        if (target.kind === 'loc') {
          this.chooseLocation(target.id);
        } else {
          this.viewItem(target.item);
        }
      } else {
        this.executeSearch();
      }
    }
  }

  isResultSelected(kind: 'action' | 'loc' | 'item', id: string): boolean {
    const idx = this.activeResultIndex();
    const target = this.flatNavigableResults()[idx];
    if (!target) {
      return false;
    }
    if (target.kind === 'action' && kind === 'action') {
      return target.action.id === id;
    }
    if (target.kind === 'loc' && kind === 'loc') {
      return target.id === id;
    }
    if (target.kind === 'item' && kind === 'item') {
      return target.item.id === id;
    }
    return false;
  }

  setHoveredEntry(kind: 'action' | 'loc' | 'item', id: string): void {
    const key = `${kind}:${id}`;
    const idx = this.flatNavigableResults().findIndex((entry) => entry.key === key);
    if (idx >= 0) {
      this.activeResultIndex.set(idx);
    }
  }

  private scrollActiveIntoView(): void {
    setTimeout(() => {
      const activeEl = this.hostRef.nativeElement.querySelector(
        '.result-item.active',
      ) as HTMLElement | null;
      if (typeof activeEl?.scrollIntoView === 'function') {
        activeEl.scrollIntoView({ block: 'nearest' });
      }
    });
  }

  triggerQuickAction(action: QuickActionEntry): void {
    this.dialogRef.close();
    switch (action.id) {
      case 'add-item':
        this.shellCoordinator.openCreateItem();
        break;
      case 'scan-qr':
        this.shellCoordinator.openScanner();
        break;
      case 'rapid-intake':
        this.shellCoordinator.openRapidIntake(
          this.shellCoordinator.activeLocationId() ?? undefined,
        );
        break;
      case 'action-center':
        void this.router.navigate(['/action-center']);
        break;
      case 'print-labels':
        void this.router.navigate(['/labels']);
        break;
    }
  }

  toggleFilters(): void {
    this.filtersOpen.set(!this.filtersOpen());
  }

  clearQuery(): void {
    this.query.set('');
    this.activeResultIndex.set(0);
    this.executeSearch();
    this.searchInput()?.nativeElement.focus();
  }

  onCategorySelected(catId: string | null): void {
    this.categoryId.set(catId);
    this.selectedAttributeName.set(null);
    this.attributeValue.set('');
    this.attributeMinNumber.set(null);
    this.attributeMaxNumber.set(null);
    this.executeSearch();
  }

  toggleOutOfPlace(): void {
    this.outOfPlaceOnly.update((v) => !v);
    this.executeSearch();
  }

  toggleLowStock(): void {
    this.lowStockOnly.update((v) => !v);
    this.executeSearch();
  }

  toggleIncludeArchived(): void {
    this.includeArchived.update((v) => !v);
    this.executeSearch();
  }

  toggleIncludeAttachmentText(): void {
    this.includeAttachmentText.update((v) => !v);
    this.executeSearch();
  }

  clearAllFilters(): void {
    this.locationId.set(null);
    this.categoryId.set(null);
    this.ownerUserId.set(null);
    this.selectedAttributeName.set(null);
    this.attributeValue.set('');
    this.attributeMinNumber.set(null);
    this.attributeMaxNumber.set(null);
    this.outOfPlaceOnly.set(false);
    this.lowStockOnly.set(false);
    this.includeArchived.set(true);
    this.includeAttachmentText.set(true);
    this.executeSearch();
  }

  executeSearch(): void {
    const requestSeq = ++this.searchRequestSeq;
    const trimmedQuery = this.query().trim();
    this.loading.set(true);

    const params: SmartSearchParams = {
      q: trimmedQuery || null,
      locationId: this.locationId(),
      categoryId: this.categoryId(),
      ownerUserId: this.ownerUserId(),
      outOfPlaceOnly: this.outOfPlaceOnly() || null,
      lowStockOnly: this.lowStockOnly() || null,
      attributeName: this.selectedAttributeName(),
      attributeValue: this.attributeValue().trim() || null,
      attributeMinNumber: this.attributeMinNumber(),
      attributeMaxNumber: this.attributeMaxNumber(),
      includeArchived: this.includeArchived(),
      includeAttachmentText: this.includeAttachmentText(),
    };

    this.searchService.search(params).subscribe({
      next: (resp) => {
        if (requestSeq !== this.searchRequestSeq) {
          return;
        }
        this.lastExecutedQuery = trimmedQuery;
        this.results.set(resp);
        const total = this.flatNavigableResults().length;
        this.activeResultIndex.set(total > 0 ? 0 : -1);
        this.loading.set(false);
      },
      error: () => {
        if (requestSeq !== this.searchRequestSeq) {
          return;
        }
        this.loading.set(false);
      },
    });
  }

  chooseLocation(locationId: string): void {
    this.dialogRef.close({ action: 'selectLocation', locationId } as SmartSearchResultAction);
  }

  viewItem(item: ItemDto): void {
    this.dialogRef.close({ action: 'viewItem', item } as SmartSearchResultAction);
  }

  editItem(item: ItemDto): void {
    this.dialogRef.close({ action: 'editItem', item } as SmartSearchResultAction);
  }

  getItemThumbnailUrl(item: ItemDto): string | null {
    if (!item.primaryPhotoAttachmentId) {
      return null;
    }
    return this.attachmentService.getAttachmentContentUrl(item.id, item.primaryPhotoAttachmentId, {
      thumbnail: true,
    });
  }

  openAttachments(item: ItemDto): void {
    this.dialogRef.close({ action: 'openAttachments', item } as SmartSearchResultAction);
  }

  restoreItem(item: ItemDto): void {
    this.loading.set(true);
    this.lifecycleService.restoreArchivedItem(item.id).subscribe({
      next: (restored) => {
        this.snackBar.open(`Restored ${restored.name} to Home Bin!`, 'Close', { duration: 3000 });
        this.executeSearch();
      },
      error: (err) => {
        this.loading.set(false);
        this.snackBar.open(err?.error?.detail || 'Failed to restore item.', 'Close', {
          duration: 4000,
        });
      },
    });
  }
}
