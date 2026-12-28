import { Component, ElementRef, OnInit, ViewChild, inject, signal } from '@angular/core';
import {
  FormBuilder,
  FormGroup,
  FormsModule,
  ReactiveFormsModule,
  Validators,
} from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatChipsModule } from '@angular/material/chips';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTabsModule } from '@angular/material/tabs';
import { MatTooltipModule } from '@angular/material/tooltip';
import { catchError, of } from 'rxjs';
import { AttachmentTypes } from '../../../core/models/attachment.models';
import { CategoryDto } from '../../../core/models/category.models';
import {
  RapidIntakeItemRequest,
  VisionDetectedItemDto,
  VisionStatusDto,
} from '../../../core/models/intake-portability.models';
import { ItemDto, ItemTypes, type ItemType } from '../../../core/models/item.models';
import { LocationNodeDto } from '../../../core/models/location.models';
import { AttachmentService } from '../../../core/services/attachment/attachment.service';
import { IntakePortabilityService } from '../../../core/services/intake-portability/intake-portability.service';
import { ItemService } from '../../../core/services/item/item.service';
import { CameraBarcodeScannerComponent } from '../../../shared/components/camera-barcode-scanner/camera-barcode-scanner.component';
import {
  SearchableSelectComponent,
  SearchableSelectOption,
} from '../../../shared/components/searchable-select/searchable-select.component';

export interface RapidIntakeDialogData {
  initialLocationId?: string | null;
  availableLocations: LocationNodeDto[];
  availableCategories: CategoryDto[];
}

export interface RapidIntakeDialogResult {
  createdCount: number;
  items: ItemDto[];
}

@Component({
  imports: [
    FormsModule,
    ReactiveFormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatFormFieldModule,
    MatInputModule,
    MatButtonModule,
    MatIconModule,
    MatSelectModule,
    MatCheckboxModule,
    MatChipsModule,
    MatSlideToggleModule,
    MatDividerModule,
    MatTabsModule,
    MatProgressSpinnerModule,
    MatTooltipModule,
    SearchableSelectComponent,
    CameraBarcodeScannerComponent,
  ],
  selector: 'app-rapid-intake-dialog',
  templateUrl: './rapid-intake-dialog.component.html',
  styleUrl: './rapid-intake-dialog.component.scss',
})
export class RapidIntakeDialogComponent implements OnInit {
  protected readonly data = inject<RapidIntakeDialogData>(MAT_DIALOG_DATA);
  protected readonly dialogRef =
    inject<MatDialogRef<RapidIntakeDialogComponent, RapidIntakeDialogResult>>(MatDialogRef);
  private readonly fb = inject(FormBuilder);
  private readonly intakeService = inject(IntakePortabilityService);
  private readonly itemService = inject(ItemService);
  private readonly attachmentService = inject(AttachmentService, { optional: true });
  private readonly snackBar = inject(MatSnackBar);

  @ViewChild('barcodeInput') private readonly barcodeInput?: ElementRef<HTMLInputElement>;
  @ViewChild('nameInput') private readonly nameInput?: ElementRef<HTMLInputElement>;

  protected readonly ItemTypes = ItemTypes;

  // Mode tab & camera / vision state
  protected readonly activeModeTab = signal<number>(0);
  protected readonly cameraTarget = signal<'barcode' | 'qr' | null>(null);
  protected readonly lookupThumbnailUrl = signal<string | null>(null);
  protected readonly importLookupThumbnail = signal<boolean>(true);
  protected readonly capturedPhotoFile = signal<File | null>(null);
  protected readonly visionStatus = signal<VisionStatusDto | null>(null);
  protected readonly visionScanning = signal<boolean>(false);
  protected readonly visionCommitting = signal<boolean>(false);
  protected readonly aiReviewRows = signal<{ checked: boolean; item: VisionDetectedItemDto }[]>([]);

  // Sticky Locked Context
  protected readonly lockedLocationId = signal<string | null>(this.data.initialLocationId ?? null);
  protected readonly lockedCategoryId = signal<string | null>(null);
  protected readonly defaultItemType = signal<ItemType>(ItemTypes.Unique);
  protected readonly defaultIsPrivate = signal<boolean>(false);

  protected readonly locationOptions: SearchableSelectOption<string | null>[] = [
    { value: null, label: 'Unassigned' },
    ...this.data.availableLocations.map((loc) => ({
      value: loc.id,
      label: `[${loc.shortCode}] ${loc.fullPath}`,
    })),
  ];

  protected readonly categoryOptions: SearchableSelectOption<string | null>[] = [
    { value: null, label: 'Auto / None' },
    ...this.data.availableCategories.map((cat) => ({
      value: cat.id,
      label: cat.name,
    })),
  ];

  // Live session state
  protected readonly sessionItems = signal<ItemDto[]>([]);
  protected readonly isSaving = signal<boolean>(false);
  protected readonly isLookingUp = signal<boolean>(false);

  protected form!: FormGroup;

  ngOnInit(): void {
    this.initForm();
    if (typeof this.intakeService.getVisionStatus === 'function') {
      this.intakeService
        .getVisionStatus()
        .pipe(catchError(() => of(null)))
        .subscribe((status) => this.visionStatus.set(status));
    }
  }

  private initForm(): void {
    this.form = this.fb.group({
      barcodeNumber: ['', [Validators.maxLength(64)]],
      name: ['', [Validators.required, Validators.maxLength(200)]],
      quantity: [1, [Validators.min(0.01)]],
      unit: ['', [Validators.maxLength(32)]],
      brand: ['', [Validators.maxLength(100)]],
      modelNumber: ['', [Validators.maxLength(100)]],
      bindQrToken: ['', [Validators.maxLength(64)]],
    });
  }

  onBarcodeLookup(): void {
    const rawBarcode = this.form.get('barcodeNumber')?.value?.trim();
    if (!rawBarcode) {
      this.nameInput?.nativeElement.focus();
      return;
    }

    this.isLookingUp.set(true);
    this.intakeService.lookupBarcode(rawBarcode).subscribe({
      next: (lookup) => {
        this.isLookingUp.set(false);
        if (lookup.found) {
          if (!this.form.get('name')?.value && lookup.name) {
            this.form.patchValue({ name: lookup.name });
          }
          if (!this.form.get('brand')?.value && lookup.brand) {
            this.form.patchValue({ brand: lookup.brand });
          }
          if (!this.form.get('modelNumber')?.value && lookup.modelNumber) {
            this.form.patchValue({ modelNumber: lookup.modelNumber });
          }
          if (!this.form.get('unit')?.value && lookup.suggestedUnit) {
            this.form.patchValue({ unit: lookup.suggestedUnit });
          }
          if (lookup.matchedCategoryId && !this.lockedCategoryId()) {
            this.lockedCategoryId.set(lookup.matchedCategoryId);
          }
          if (lookup.suggestedItemType !== undefined && lookup.suggestedItemType !== null) {
            this.defaultItemType.set(lookup.suggestedItemType);
          }
          this.lookupThumbnailUrl.set(lookup.thumbnailUrl ?? null);
          this.snackBar.open(`Found: ${lookup.name}`, 'OK', { duration: 2500 });
        } else {
          this.lookupThumbnailUrl.set(null);
          this.snackBar.open('Barcode not in catalog.', 'OK', { duration: 2000 });
        }
        this.nameInput?.nativeElement.focus();
      },
      error: () => {
        this.isLookingUp.set(false);
        this.nameInput?.nativeElement.focus();
      },
    });
  }

  onCameraCodeScanned(code: string): void {
    const target = this.cameraTarget();
    this.cameraTarget.set(null);
    if (target === 'barcode') {
      this.form.patchValue({ barcodeNumber: code });
      this.onBarcodeLookup();
    } else if (target === 'qr') {
      this.form.patchValue({ bindQrToken: code });
    }
  }

  onPhotoCaptured(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0] ?? null;
    this.capturedPhotoFile.set(file);
  }

  onVisionPhotoSelected(event: Event, mode: 'bin' | 'receipt'): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;

    this.visionScanning.set(true);
    const req$ =
      mode === 'bin'
        ? this.intakeService.scanBinPhoto(file)
        : this.intakeService.scanReceiptPhoto(file, false);

    req$.subscribe({
      next: (resp) => {
        this.visionScanning.set(false);
        input.value = '';
        if (!resp.enabled) {
          this.snackBar.open(resp.message || 'AI Vision is disabled on this server.', 'OK', {
            duration: 4000,
          });
          return;
        }
        this.aiReviewRows.set(resp.items.map((item) => ({ checked: true, item: { ...item } })));
        this.snackBar.open(`Detected ${resp.items.length} candidate item(s).`, 'OK', {
          duration: 3000,
        });
      },
      error: (err) => {
        this.visionScanning.set(false);
        input.value = '';
        this.snackBar.open(err?.error?.detail || 'Failed to analyze photo.', 'Close', {
          duration: 4000,
        });
      },
    });
  }

  toggleAiRowChecked(index: number, checked: boolean): void {
    this.aiReviewRows.update((rows) =>
      rows.map((r, idx) => (idx === index ? { ...r, checked } : r)),
    );
  }

  commitAiBatch(): void {
    const selected = this.aiReviewRows()
      .filter((r) => r.checked && r.item.name.trim())
      .map((r): RapidIntakeItemRequest => ({
        name: r.item.name.trim(),
        homeLocationId: this.lockedLocationId() || null,
        categoryId: this.lockedCategoryId() || null,
        itemType: (r.item.suggestedQuantity ?? 1) > 1 ? ItemTypes.Quantity : this.defaultItemType(),
        currentQuantity: r.item.suggestedQuantity ?? 1,
        unit: r.item.unit?.trim() || null,
        brand: r.item.brand?.trim() || null,
        modelNumber: r.item.modelNumber?.trim() || null,
        serialNumber: r.item.serialNumber?.trim() || null,
        barcodeNumber: r.item.barcodeNumber?.trim() || null,
        purchasePrice: r.item.purchasePrice ?? null,
        isPrivate: this.defaultIsPrivate(),
      }));

    if (selected.length === 0 || this.visionCommitting()) return;

    this.visionCommitting.set(true);
    this.intakeService
      .createRapidBatch({
        defaultHomeLocationId: this.lockedLocationId() || null,
        defaultCategoryId: this.lockedCategoryId() || null,
        defaultIsPrivate: this.defaultIsPrivate(),
        items: selected,
      })
      .subscribe({
        next: (res) => {
          this.visionCommitting.set(false);
          this.sessionItems.update((items) => [...res.createdItems, ...items]);
          this.aiReviewRows.set([]);
          this.activeModeTab.set(0);
          this.snackBar.open(`Committed ${res.createdCount} AI-detected item(s)!`, 'OK', {
            duration: 3000,
          });
        },
        error: (err) => {
          this.visionCommitting.set(false);
          this.snackBar.open(err?.error?.detail || 'Batch commit failed.', 'Close', {
            duration: 4000,
          });
        },
      });
  }

  onSaveAndAddNext(): void {
    if (this.form.invalid || this.isSaving()) {
      return;
    }

    const val = this.form.value;
    const isQty = this.defaultItemType() === ItemTypes.Quantity;
    const thumbToImport =
      this.lookupThumbnailUrl() && this.importLookupThumbnail()
        ? this.lookupThumbnailUrl()
        : undefined;

    const req: RapidIntakeItemRequest = {
      name: val.name.trim(),
      homeLocationId: this.lockedLocationId() || null,
      categoryId: this.lockedCategoryId() || null,
      itemType: this.defaultItemType(),
      isPrivate: this.defaultIsPrivate(),
      barcodeNumber: val.barcodeNumber?.trim() || null,
      brand: val.brand?.trim() || null,
      modelNumber: val.modelNumber?.trim() || null,
      currentQuantity: isQty ? (val.quantity ?? 1) : 1,
      unit: isQty ? val.unit?.trim() || null : null,
      bindQrToken: val.bindQrToken?.trim() || null,
      ...(thumbToImport ? { importThumbnailUrl: thumbToImport } : {}),
    };

    const localPhoto = this.capturedPhotoFile();

    this.isSaving.set(true);
    this.intakeService.createRapidItem(req).subscribe({
      next: (created) => {
        this.isSaving.set(false);
        this.sessionItems.update((items) => [created, ...items]);

        if (localPhoto && this.attachmentService) {
          this.attachmentService
            .uploadAttachment(created.id, localPhoto, {
              attachmentType: AttachmentTypes.Photo,
              isPrimaryPhoto: !created.primaryPhotoAttachmentId,
            })
            .subscribe();
        }

        // Reset fast entry inputs while preserving locked context
        this.form.reset({
          barcodeNumber: '',
          name: '',
          quantity: 1,
          unit: '',
          brand: '',
          modelNumber: '',
          bindQrToken: '',
        });
        this.lookupThumbnailUrl.set(null);
        this.capturedPhotoFile.set(null);

        this.barcodeInput?.nativeElement.focus();
        this.snackBar.open(`Added [${created.shortCode}] ${created.name}`, undefined, {
          duration: 2000,
        });
      },
      error: (err) => {
        this.isSaving.set(false);
        const msg = err?.error?.detail || err?.error?.title || 'Failed to create item.';
        this.snackBar.open(msg, 'Dismiss', { duration: 4000 });
      },
    });
  }

  onAdjustQuantity(item: ItemDto, delta: number): void {
    const newQty = (item.currentQuantity ?? 1) + delta;
    if (newQty < 0) {
      return;
    }

    this.itemService.adjustQuantity(item.id, { delta }).subscribe({
      next: (updated) => {
        this.sessionItems.update((items) =>
          items.map((i) =>
            i.id === item.id ? { ...i, currentQuantity: updated.currentQuantity } : i,
          ),
        );
      },
      error: () => {
        this.snackBar.open('Failed to update quantity.', 'Dismiss', { duration: 2500 });
      },
    });
  }

  onCloneToForm(item: ItemDto): void {
    this.form.patchValue({
      name: item.name,
      barcodeNumber: item.barcodeNumber ?? '',
      brand: item.brand ?? '',
      modelNumber: item.modelNumber ?? '',
      quantity: item.currentQuantity,
      unit: item.unit ?? '',
    });
    if (item.categoryId) {
      this.lockedCategoryId.set(item.categoryId);
    }
    this.defaultItemType.set(item.itemType);
    this.nameInput?.nativeElement.focus();
  }

  onUndoItem(item: ItemDto): void {
    this.itemService.deleteItem(item.id).subscribe({
      next: () => {
        this.sessionItems.update((items) => items.filter((i) => i.id !== item.id));
        this.snackBar.open(`Deleted [${item.shortCode}]`, undefined, { duration: 2000 });
      },
      error: () => {
        this.snackBar.open('Failed to delete item.', 'Dismiss', { duration: 2500 });
      },
    });
  }

  onClose(): void {
    this.dialogRef.close({
      createdCount: this.sessionItems().length,
      items: this.sessionItems(),
    });
  }
}
