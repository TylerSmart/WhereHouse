import { Component, ElementRef, OnInit, ViewChild, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatCardModule } from '@angular/material/card';
import { MatChipsModule } from '@angular/material/chips';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
} from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar, MatSnackBarModule } from '@angular/material/snack-bar';
import { MatTabsModule } from '@angular/material/tabs';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ItemDto } from '../../../core/models/item.models';
import { LocationNodeDto } from '../../../core/models/location.models';
import {
  BulkAuditOutcomeType,
  BulkAuditOutcomeTypes,
  BulkScanAuditItemResultDto,
  PrintableLabelItem,
  QrTargetType,
  QrTargetTypes,
  ScanResolutionDto,
  ScanResolutionTypes,
} from '../../../core/models/qrcode.models';
import { QrCodeService } from '../../../core/services/qrcode/qrcode.service';
import { OfflineQueueService } from '../../../core/services/offline/offline-queue.service';
import { CheckoutLoadoutService } from '../../../core/services/checkout-loadout/checkout-loadout.service';
import { AttachmentService } from '../../../core/services/attachment/attachment.service';
import { ItemService } from '../../../core/services/item/item.service';
import { LocationService } from '../../../core/services/location/location.service';
import { AuthImageComponent } from '../../../shared/components/auth-image/auth-image.component';
import { CameraBarcodeScannerComponent } from '../../../shared/components/camera-barcode-scanner/camera-barcode-scanner.component';
import {
  SearchableSelectComponent,
  SearchableSelectOption,
} from '../../../shared/components/searchable-select/searchable-select.component';

export interface ScannerDialogData {
  initialCode?: string | null;
  availableLocations: LocationNodeDto[];
  availableItems: ItemDto[];
}

export type ScannerDialogAction =
  | { action: 'selectLocation'; locationId: string }
  | { action: 'editItem'; item: ItemDto }
  | { action: 'printLabel'; label: PrintableLabelItem };

@Component({
  imports: [
    FormsModule,
    MatDialogContent,
    MatDialogActions,
    MatTabsModule,
    MatFormFieldModule,
    MatInputModule,
    MatButtonModule,
    MatButtonToggleModule,
    MatCardModule,
    MatIconModule,
    MatSelectModule,
    MatChipsModule,
    MatDividerModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
    MatSnackBarModule,
    AuthImageComponent,
    SearchableSelectComponent,
    CameraBarcodeScannerComponent,
  ],
  selector: 'app-scanner-dialog',
  templateUrl: './scanner-dialog.component.html',
  styleUrl: './scanner-dialog.component.scss',
})
export class ScannerDialogComponent implements OnInit {
  readonly data = inject<ScannerDialogData>(MAT_DIALOG_DATA);
  private readonly dialogRef = inject(MatDialogRef<ScannerDialogComponent>);
  private readonly qrcodeService = inject(QrCodeService);
  private readonly checkoutLoadoutService = inject(CheckoutLoadoutService);
  private readonly attachmentService = inject(AttachmentService);
  private readonly locationService = inject(LocationService);
  private readonly itemService = inject(ItemService);
  private readonly offlineQueue = inject(OfflineQueueService);
  private readonly snackBar = inject(MatSnackBar);

  readonly ResolutionTypes = ScanResolutionTypes;
  readonly TargetTypes = QrTargetTypes;
  readonly OutcomeTypes = BulkAuditOutcomeTypes;

  @ViewChild('scanInput') scanInput?: ElementRef<HTMLInputElement>;
  @ViewChild('auditInput') auditInput?: ElementRef<HTMLInputElement>;

  // Tab state (0: View/X-Ray, 1: Audit Move)
  readonly selectedTabIndex = signal(0);

  // Tab 1 state
  readonly scanCodeInput = signal('');
  readonly isLoading = signal(false);
  readonly resolution = signal<ScanResolutionDto | null>(null);
  readonly cameraActive = signal(false);

  // Binding sub-form state
  readonly bindMode = signal<'existing' | 'create'>('existing');
  readonly bindTargetType = signal<QrTargetType>(QrTargetTypes.LocationNode);
  readonly bindTargetId = signal('');
  readonly bindLabelNote = signal('');
  readonly createEntityKind = signal<'location' | 'container' | 'item'>('container');
  readonly createEntityName = signal('');
  readonly createParentLocationId = signal<string | null>(null);
  readonly isBinding = signal(false);

  // Tab 2 Audit Move state
  readonly auditDestinationId = signal('');
  readonly auditCodeInput = signal('');
  readonly auditCameraMode = signal<'none' | 'destination' | 'continuous'>('none');
  readonly isAuditing = signal(false);
  readonly auditLog = signal<BulkScanAuditItemResultDto[]>([]);

  readonly auditDestination = computed(() => {
    const id = this.auditDestinationId();
    return this.data.availableLocations.find((l) => l.id === id) ?? null;
  });

  readonly bindLocationOptions = computed<SearchableSelectOption<string>[]>(() =>
    this.data.availableLocations.map((loc) => ({
      value: loc.id,
      label: `${loc.shortCode} — ${loc.name}`,
      sublabel: loc.fullPath,
    })),
  );

  readonly bindItemOptions = computed<SearchableSelectOption<string>[]>(() =>
    this.data.availableItems.map((itm) => ({
      value: itm.id,
      label: `${itm.shortCode} — ${itm.name}`,
      sublabel: itm.brand || 'No Brand',
    })),
  );

  readonly bindTargetOptions = computed<SearchableSelectOption<string>[]>(() =>
    this.bindTargetType() === QrTargetTypes.LocationNode
      ? this.bindLocationOptions()
      : this.bindItemOptions(),
  );

  readonly totalMovedCount = computed(
    () =>
      this.auditLog().filter(
        (e) =>
          e.outcome === BulkAuditOutcomeTypes.MovedContainer ||
          e.outcome === BulkAuditOutcomeTypes.MovedItem,
      ).length,
  );

  readonly totalVerifiedCount = computed(
    () => this.auditLog().filter((e) => e.outcome === BulkAuditOutcomeTypes.AuditedPresent).length,
  );

  readonly totalSkippedCount = computed(
    () =>
      this.auditLog().filter(
        (e) =>
          e.outcome !== BulkAuditOutcomeTypes.MovedContainer &&
          e.outcome !== BulkAuditOutcomeTypes.MovedItem &&
          e.outcome !== BulkAuditOutcomeTypes.AuditedPresent,
      ).length,
  );

  readonly destinationParentOptions = computed<SearchableSelectOption<string | null>[]>(() => [
    { value: null, label: 'Top-Level (Root Location)' },
    ...this.bindLocationOptions(),
  ]);

  ngOnInit(): void {
    if (this.data.initialCode && this.data.initialCode.trim()) {
      this.scanCodeInput.set(this.data.initialCode.trim());
      this.executeScan();
    }
  }

  close(): void {
    this.cameraActive.set(false);
    this.auditCameraMode.set('none');
    this.dialogRef.close();
  }

  // --- Scan-to-View ---
  executeScan(): void {
    const raw = this.scanCodeInput().trim();
    if (!raw) return;

    this.isLoading.set(true);
    this.qrcodeService.resolveScan(raw).subscribe({
      next: (res) => {
        this.resolution.set(res);
        this.isLoading.set(false);
      },
      error: (err) => {
        this.isLoading.set(false);
        const msg = err?.error?.detail || err?.error?.title || 'Failed to resolve scan.';
        this.snackBar.open(msg, 'Close', { duration: 4000 });
      },
    });
  }

  executeBind(): void {
    const res = this.resolution();
    if (!res || !this.bindTargetId()) return;

    this.isBinding.set(true);
    this.qrcodeService
      .bindQrCode(res.scannedCode, {
        targetType: this.bindTargetType(),
        targetId: this.bindTargetId(),
        labelNote: this.bindLabelNote() || null,
      })
      .subscribe({
        next: () => {
          this.isBinding.set(false);
          this.snackBar.open('QR code bound successfully!', 'OK', {
            duration: 3000,
          });
          // Re-scan to show the live X-Ray view
          this.executeScan();
        },
        error: (err) => {
          this.isBinding.set(false);
          const msg = err?.error?.detail || err?.error?.title || 'Failed to bind QR code.';
          this.snackBar.open(msg, 'Close', { duration: 4000 });
        },
      });
  }

  executeCreateAndBind(): void {
    const res = this.resolution();
    const name = this.createEntityName().trim();
    if (!res || !name) return;

    this.isBinding.set(true);
    const kind = this.createEntityKind();

    if (kind === 'item') {
      this.itemService
        .createItem({
          name,
          homeLocationId: this.createParentLocationId(),
        })
        .subscribe({
          next: (createdItem) => {
            this.qrcodeService
              .bindQrCode(res.scannedCode, {
                targetType: QrTargetTypes.Item,
                targetId: createdItem.id,
                labelNote: this.bindLabelNote() || null,
              })
              .subscribe({
                next: () => {
                  this.isBinding.set(false);
                  this.createEntityName.set('');
                  this.snackBar.open(`Created "${createdItem.name}" and bound QR sticker!`, 'OK', {
                    duration: 3000,
                  });
                  this.executeScan();
                },
                error: (err) => {
                  this.isBinding.set(false);
                  this.snackBar.open(
                    err?.error?.detail || 'Item created, but QR bind failed.',
                    'Close',
                    {
                      duration: 4000,
                    },
                  );
                },
              });
          },
          error: (err) => {
            this.isBinding.set(false);
            this.snackBar.open(err?.error?.detail || 'Failed to create item.', 'Close', {
              duration: 4000,
            });
          },
        });
      return;
    }

    this.locationService
      .createLocation({
        name,
        nodeType: kind === 'container' ? 1 : 0,
        parentId: this.createParentLocationId(),
      })
      .subscribe({
        next: (createdLoc) => {
          this.qrcodeService
            .bindQrCode(res.scannedCode, {
              targetType: QrTargetTypes.LocationNode,
              targetId: createdLoc.id,
              labelNote: this.bindLabelNote() || null,
            })
            .subscribe({
              next: () => {
                this.isBinding.set(false);
                this.createEntityName.set('');
                this.snackBar.open(`Created "${createdLoc.name}" and bound QR sticker!`, 'OK', {
                  duration: 3000,
                });
                this.executeScan();
              },
              error: (err) => {
                this.isBinding.set(false);
                this.snackBar.open(
                  err?.error?.detail || 'Location created, but QR bind failed.',
                  'Close',
                  {
                    duration: 4000,
                  },
                );
              },
            });
        },
        error: (err) => {
          this.isBinding.set(false);
          this.snackBar.open(err?.error?.detail || 'Failed to create location.', 'Close', {
            duration: 4000,
          });
        },
      });
  }

  // --- Camera controls ---
  onTab1CameraScanned(code: string): void {
    this.scanCodeInput.set(code);
    this.cameraActive.set(false);
    this.executeScan();
  }

  onAuditCameraScanned(code: string): void {
    if (this.auditCameraMode() === 'destination') {
      this.auditCameraMode.set('none');
      this.qrcodeService.resolveScan(code).subscribe({
        next: (res) => {
          if (res.location) {
            this.auditDestinationId.set(res.location.id);
            this.snackBar.open(`Destination locked: ${res.location.name}`, 'OK', {
              duration: 2500,
            });
          } else {
            this.snackBar.open('Scanned code is not a location or container.', 'Close', {
              duration: 3000,
            });
          }
        },
      });
      return;
    }

    this.auditCodeInput.set(code);
    this.executeAuditScan();
  }

  // --- Actions ---
  openLocation(locationId: string): void {
    this.close();
    this.dialogRef.close({ action: 'selectLocation', locationId } as ScannerDialogAction);
  }

  openItem(item: ItemDto): void {
    this.close();
    this.dialogRef.close({ action: 'editItem', item } as ScannerDialogAction);
  }

  printLocationLabel(loc: LocationNodeDto): void {
    const label: PrintableLabelItem = {
      code: loc.shortCode,
      title: loc.name,
      subtitle: loc.fullPath,
      badgeText: loc.containerStyle || (loc.nodeType === 1 ? 'BIN' : 'LOC'),
      primaryColor: loc.primaryColor || null,
      accentColor: loc.accentColor || null,
    };
    this.close();
    this.dialogRef.close({ action: 'printLabel', label } as ScannerDialogAction);
  }

  printItemLabel(item: ItemDto): void {
    const label: PrintableLabelItem = {
      code: item.shortCode,
      title: item.name,
      subtitle: item.homeLocationFullPath || item.brand || null,
      badgeText: item.unit ? `${item.currentQuantity} ${item.unit}` : 'ITEM',
      primaryColor: null,
      accentColor: null,
    };
    this.close();
    this.dialogRef.close({ action: 'printLabel', label } as ScannerDialogAction);
  }

  // --- Tab 2: Audit Move ---
  executeAuditScan(): void {
    const destId = this.auditDestinationId();
    const rawCode = this.auditCodeInput().trim();
    if (!destId || !rawCode) return;

    this.isAuditing.set(true);
    this.qrcodeService
      .bulkMoveAudit({
        destinationLocationId: destId,
        scannedCodes: [rawCode],
      })
      .subscribe({
        next: (res) => {
          this.isAuditing.set(false);
          this.auditCodeInput.set('');
          if (res.results.length > 0) {
            this.auditLog.update((log) => [...res.results, ...log]);
          }
        },
        error: (err) => {
          this.isAuditing.set(false);
          const msg = err?.error?.detail || err?.error?.title || 'Failed to execute audit move.';
          this.snackBar.open(msg, 'Close', { duration: 4000 });
        },
      });
  }

  clearAuditLog(): void {
    this.auditLog.set([]);
  }

  getOutcomeClass(outcome: BulkAuditOutcomeType): string {
    if (
      outcome === BulkAuditOutcomeTypes.MovedContainer ||
      outcome === BulkAuditOutcomeTypes.MovedItem
    ) {
      return 'row-moved';
    }
    if (outcome === BulkAuditOutcomeTypes.AuditedPresent) {
      return 'row-present';
    }
    return 'row-skipped';
  }

  getOutcomeIcon(outcome: BulkAuditOutcomeType): string {
    switch (outcome) {
      case BulkAuditOutcomeTypes.MovedContainer:
        return 'inventory_2';
      case BulkAuditOutcomeTypes.MovedItem:
        return 'category';
      case BulkAuditOutcomeTypes.AuditedPresent:
        return 'check_circle';
      case BulkAuditOutcomeTypes.SkippedPrivate:
        return 'lock';
      case BulkAuditOutcomeTypes.SkippedInvalidCycle:
        return 'change_circle';
      case BulkAuditOutcomeTypes.UnassignedQr:
        return 'qr_code_2';
      default:
        return 'help_outline';
    }
  }

  getOutcomeLabel(outcome: BulkAuditOutcomeType): string {
    switch (outcome) {
      case BulkAuditOutcomeTypes.MovedContainer:
        return 'Moved Container';
      case BulkAuditOutcomeTypes.MovedItem:
        return 'Moved Item';
      case BulkAuditOutcomeTypes.AuditedPresent:
        return 'Confirmed';
      case BulkAuditOutcomeTypes.SkippedPrivate:
        return 'Private';
      case BulkAuditOutcomeTypes.SkippedInvalidCycle:
        return 'Invalid Loop';
      case BulkAuditOutcomeTypes.UnassignedQr:
        return 'Unassigned';
      default:
        return 'Not Found';
    }
  }

  getStatusText(status: number): string {
    switch (status) {
      case 0:
        return 'In Place';
      case 1:
        return 'In Use';
      case 2:
        return 'Loaned Out';
      case 3:
        return 'Staged to Sell';
      case 4:
        return 'Staged to Donate';
      case 5:
        return 'Archived';
      default:
        return 'Unknown';
    }
  }

  getConditionText(cond: number): string {
    switch (cond) {
      case 0:
        return 'New';
      case 1:
        return 'Excellent';
      case 2:
        return 'Good';
      case 3:
        return 'Fair';
      case 4:
        return 'Broken';
      default:
        return 'Unknown';
    }
  }

  quickGrabItem(itm: ItemDto): void {
    this.checkoutLoadoutService
      .checkoutItem(itm.id, {
        isExternalLoan: false,
        projectOrNote: 'Grabbed via QR Scanner',
      })
      .subscribe({
        next: (updated) => {
          this.snackBar.open(`Checked out "${updated.name}" (In Use)`, 'OK', { duration: 3000 });
          this.updateItemInView(updated);
        },
        error: (err) => {
          this.snackBar.open(err.error?.detail || 'Failed to grab item', 'OK', { duration: 3000 });
        },
      });
  }

  quickReturnItem(itm: ItemDto): void {
    const request = { returnNote: 'Returned via QR Scanner' };
    if (!this.offlineQueue.refreshOnlineState()) {
      void this.offlineQueue.enqueue({
        kind: 'returnItem',
        itemId: itm.id,
        itemName: itm.name,
        request,
      });
      this.updateItemInView({ ...itm, status: 0 });
      this.snackBar.open(`Offline: queued return for "${itm.name}".`, 'OK', { duration: 3000 });
      return;
    }

    this.checkoutLoadoutService.returnItem(itm.id, request).subscribe({
      next: (updated) => {
        this.snackBar.open(`Returned "${updated.name}" to home bin`, 'OK', { duration: 3000 });
        this.updateItemInView(updated);
      },
      error: (err) => {
        if (this.offlineQueue.isNetworkError(err)) {
          void this.offlineQueue.enqueue({
            kind: 'returnItem',
            itemId: itm.id,
            itemName: itm.name,
            request,
          });
          this.updateItemInView({ ...itm, status: 0 });
          this.snackBar.open(`Offline: queued return for "${itm.name}".`, 'OK', { duration: 3000 });
          return;
        }
        this.snackBar.open(err.error?.detail || 'Failed to return item', 'OK', {
          duration: 3000,
        });
      },
    });
  }

  private updateItemInView(updated: ItemDto): void {
    const cur = this.resolution();
    if (!cur) return;
    if (cur.item?.id === updated.id) {
      this.resolution.set({ ...cur, item: updated });
    }
    if (cur.locationItems) {
      const updatedList = cur.locationItems.map((i) => (i.id === updated.id ? updated : i));
      this.resolution.set({ ...cur, locationItems: updatedList });
    }
  }

  getItemThumbnailUrl(item: ItemDto): string | null {
    if (!item.primaryPhotoAttachmentId) {
      return null;
    }
    return this.attachmentService.getAttachmentContentUrl(item.id, item.primaryPhotoAttachmentId, {
      thumbnail: true,
    });
  }
}
