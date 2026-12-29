import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatChipsModule } from '@angular/material/chips';
import {
  MAT_DIALOG_DATA,
  MatDialog,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatListModule } from '@angular/material/list';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { forkJoin, of } from 'rxjs';
import { catchError } from 'rxjs/operators';
import { OfflineQueueService } from '../../../core/services/offline/offline-queue.service';
import { AttachmentTypes, ItemAttachmentDto } from '../../../core/models/attachment.models';
import { CheckoutActionTypes, CheckoutLogDto } from '../../../core/models/checkout-loadout.models';
import {
  ItemConditions,
  ItemDto,
  ItemStatus,
  ItemStatuses,
  ItemType,
  ItemTypes,
} from '../../../core/models/item.models';
import {
  MAINTENANCE_DUE_STATUS_LABELS,
  MaintenanceLogDto,
  MaintenanceScheduleDto,
} from '../../../core/models/maintenance.models';
import { PrintableLabelItem } from '../../../core/models/qrcode.models';
import { AttachmentService } from '../../../core/services/attachment/attachment.service';
import { CheckoutLoadoutService } from '../../../core/services/checkout-loadout/checkout-loadout.service';
import { ItemService } from '../../../core/services/item/item.service';
import { MaintenanceService } from '../../../core/services/maintenance/maintenance.service';
import { AuthMediaService } from '../../../core/services/media/auth-media.service';
import { NfcService } from '../../../core/services/nfc/nfc.service';
import { AuthImageComponent } from '../../../shared/components/auth-image/auth-image.component';
import { CheckoutReturnDialogComponent } from '../checkout-return-dialog/checkout-return-dialog.component';
import { ItemAttachmentsDialogComponent } from '../item-attachments-dialog/item-attachments-dialog.component';
import {
  MaintenanceDialogComponent,
  MaintenanceDialogData,
} from '../maintenance-dialog/maintenance-dialog.component';

export interface ItemDetailDrawerData {
  item: ItemDto;
}

export type ItemDetailDrawerAction =
  | { action: 'editItem'; item: ItemDto }
  | { action: 'selectLocation'; locationId: string }
  | { action: 'printLabel'; label: PrintableLabelItem }
  | { action: 'mutated' };

export interface TimelineEntry {
  id: string;
  timestamp: string;
  kind: 'checkout' | 'loan' | 'return' | 'maintenance';
  icon: string;
  title: string;
  subtitle: string;
}

/** Read-first Item Inspector slide-over drawer with photo gallery, quick actions, inline previews, and activity timeline. */
@Component({
  selector: 'app-item-detail-drawer',
  templateUrl: './item-detail-drawer.component.html',
  styleUrl: './item-detail-drawer.component.scss',
  imports: [
    CurrencyPipe,
    DatePipe,
    FormsModule,
    MatButtonModule,
    MatIconModule,
    MatDividerModule,
    MatChipsModule,
    MatFormFieldModule,
    MatInputModule,
    MatListModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    AuthImageComponent,
  ],
})
export class ItemDetailDrawerComponent implements OnInit {
  protected readonly data = inject<ItemDetailDrawerData>(MAT_DIALOG_DATA);
  protected readonly dialogRef = inject(
    MatDialogRef<ItemDetailDrawerComponent, ItemDetailDrawerAction | undefined>,
  );
  private readonly dialog = inject(MatDialog);
  private readonly itemService = inject(ItemService);
  private readonly attachmentService = inject(AttachmentService);
  protected readonly checkoutLoadoutService = inject(CheckoutLoadoutService);
  private readonly maintenanceService = inject(MaintenanceService);
  private readonly authMediaService = inject(AuthMediaService);
  protected readonly nfcService = inject(NfcService);
  private readonly offlineQueue = inject(OfflineQueueService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly sanitizer = inject(DomSanitizer);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly ItemTypes = ItemTypes;
  protected readonly ItemStatuses = ItemStatuses;
  protected readonly ItemConditions = ItemConditions;
  protected readonly AttachmentTypes = AttachmentTypes;
  protected readonly dueStatusLabels = MAINTENANCE_DUE_STATUS_LABELS;

  protected readonly item = signal<ItemDto>(this.data.item);
  protected readonly loading = signal<boolean>(true);
  protected readonly attachments = signal<ItemAttachmentDto[]>([]);
  protected readonly checkoutLogs = signal<CheckoutLogDto[]>([]);
  protected readonly maintenanceSchedules = signal<MaintenanceScheduleDto[]>([]);
  protected readonly maintenanceLogs = signal<MaintenanceLogDto[]>([]);
  protected readonly selectedPhotoId = signal<string | null>(
    this.data.item.primaryPhotoAttachmentId ?? null,
  );
  protected readonly previewAttachment = signal<ItemAttachmentDto | null>(null);
  protected readonly previewSafeUrl = signal<SafeResourceUrl | null>(null);
  protected readonly previewTextContent = signal<string | null>(null);
  protected readonly previewLoading = signal<boolean>(false);
  protected readonly uploadingPhoto = signal<boolean>(false);
  protected readonly editingQty = signal<boolean>(false);
  protected customQtyInput = this.data.item.currentQuantity;

  private activePreviewObjectUrl: string | null = null;
  private hasMutated = false;

  protected readonly photoAttachments = computed(() =>
    this.attachments().filter((a) => a.attachmentType === AttachmentTypes.Photo),
  );

  protected readonly activeHeroPhotoUrl = computed(() => {
    const itm = this.item();
    const chosenId =
      this.selectedPhotoId() ??
      this.photoAttachments().find((p) => p.isPrimaryPhoto)?.id ??
      this.photoAttachments()[0]?.id ??
      itm.primaryPhotoAttachmentId;

    if (!chosenId) {
      return null;
    }

    return this.attachmentService.getAttachmentContentUrl(itm.id, chosenId, { inline: true });
  });

  protected readonly timeline = computed<TimelineEntry[]>(() => {
    const entries: TimelineEntry[] = [];

    for (const log of this.checkoutLogs()) {
      let kind: TimelineEntry['kind'] = 'checkout';
      let icon = 'outbox';
      let title = `Checked out by ${log.performedByUsername}`;

      if (log.actionType === CheckoutActionTypes.LoanOutExternal) {
        kind = 'loan';
        icon = 'person_search';
        title = `Loaned to ${log.borrowerName || 'borrower'}`;
      } else if (log.actionType === CheckoutActionTypes.ReturnToHome) {
        kind = 'return';
        icon = 'move_to_inbox';
        title = `Returned by ${log.performedByUsername}`;
      }

      const parts: string[] = [];
      if (log.projectOrNote) parts.push(log.projectOrNote);
      if (log.loadoutName) parts.push(`Loadout: ${log.loadoutName}`);
      if (log.quantityConsumed && log.quantityConsumed > 0) {
        parts.push(`Used ${log.quantityConsumed}`);
      }

      entries.push({
        id: `chk-${log.id}`,
        timestamp: log.occurredAt,
        kind,
        icon,
        title,
        subtitle: parts.join(' • '),
      });
    }

    for (const m of this.maintenanceLogs()) {
      const parts: string[] = [`By ${m.completedByUsername}`];
      if (m.cost !== null && m.cost !== undefined && m.cost > 0) {
        parts.push(`$${m.cost.toFixed(2)}`);
      }
      if (m.notes) parts.push(m.notes);

      entries.push({
        id: `mnt-${m.id}`,
        timestamp: m.completedAt,
        kind: 'maintenance',
        icon: 'build_circle',
        title: `Completed: ${m.scheduleTitle}`,
        subtitle: parts.join(' • '),
      });
    }

    return entries.sort(
      (a, b) => new Date(b.timestamp).getTime() - new Date(a.timestamp).getTime(),
    );
  });

  constructor() {
    this.destroyRef.onDestroy(() => {
      this.revokePreviewObjectUrl();
    });
  }

  ngOnInit(): void {
    this.loadItemDetails(this.data.item.id);
  }

  loadItemDetails(itemId: string): void {
    this.loading.set(true);

    forkJoin({
      item: this.itemService.getItemById(itemId).pipe(catchError(() => of(this.item()))),
      attachments: this.attachmentService.getAttachments(itemId).pipe(catchError(() => of([]))),
      history: this.checkoutLoadoutService
        .getItemCheckoutHistory(itemId)
        .pipe(catchError(() => of([]))),
      schedules: this.maintenanceService.getItemSchedules(itemId).pipe(catchError(() => of([]))),
      logs: this.maintenanceService.getItemLogs(itemId).pipe(catchError(() => of([]))),
    }).subscribe((res) => {
      this.item.set(res.item);
      this.customQtyInput = res.item.currentQuantity;
      this.attachments.set(res.attachments);
      this.checkoutLogs.set(res.history);
      this.maintenanceSchedules.set(res.schedules);
      this.maintenanceLogs.set(res.logs);

      const primary =
        res.attachments.find((a) => a.isPrimaryPhoto) ??
        res.attachments.find((a) => a.attachmentType === AttachmentTypes.Photo);
      this.selectedPhotoId.set(primary?.id ?? res.item.primaryPhotoAttachmentId ?? null);
      this.loading.set(false);
    });
  }

  close(): void {
    this.dialogRef.close(this.hasMutated ? { action: 'mutated' } : undefined);
  }

  onEdit(): void {
    this.dialogRef.close({ action: 'editItem', item: this.item() });
  }

  onJumpToLocation(): void {
    const locId = this.item().homeLocationId;
    if (locId) {
      this.dialogRef.close({ action: 'selectLocation', locationId: locId });
    }
  }

  onPrintLabel(): void {
    const itm = this.item();
    this.dialogRef.close({
      action: 'printLabel',
      label: {
        code: itm.shortCode,
        title: itm.name,
        subtitle: itm.homeLocationFullPath || itm.brand || null,
        badgeText: itm.unit ? `${itm.currentQuantity} ${itm.unit}` : 'ITEM',
        primaryColor: null,
        accentColor: null,
      },
    });
  }

  onCopyDeepLink(): void {
    const code = this.item().shortCode;
    void this.nfcService.copyDeepLink(code).then((copied) => {
      if (copied) {
        this.snackBar.open(`Copied scan link for ${code}`, 'OK', { duration: 2500 });
      }
    });
  }

  async onWriteNfcTag(): Promise<void> {
    const code = this.item().shortCode;
    try {
      await this.nfcService.writeUrlTag(this.nfcService.getDeepLinkUrl(code));
      this.snackBar.open(`Wrote NFC tag for ${code}!`, 'OK', { duration: 3000 });
    } catch (err) {
      const msg = err instanceof Error ? err.message : 'Failed to write NFC tag.';
      this.snackBar.open(msg, 'Close', { duration: 4000 });
    }
  }

  onToggleCart(): void {
    const itm = this.item();
    if (this.checkoutLoadoutService.isInCart(itm.id)) {
      this.checkoutLoadoutService.removeFromCart(itm.id);
      this.snackBar.open(`Removed "${itm.name}" from Project Cart`, 'OK', { duration: 2500 });
    } else {
      this.checkoutLoadoutService.addToCart(itm);
      this.snackBar.open(`Added "${itm.name}" to Project Cart`, 'OK', { duration: 2500 });
    }
  }

  onQuickGrab(): void {
    const itm = this.item();
    this.checkoutLoadoutService
      .checkoutItem(itm.id, {
        isExternalLoan: false,
        projectOrNote: 'Checked out from Inspector Drawer',
      })
      .subscribe({
        next: (updated) => {
          this.hasMutated = true;
          this.item.set(updated);
          this.loadItemDetails(updated.id);
          this.snackBar.open(`Checked out "${updated.name}"`, 'OK', { duration: 3000 });
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Failed to check out item', 'Close', {
            duration: 3000,
          });
        },
      });
  }

  onQuickReturn(): void {
    const itm = this.item();
    const request = { returnNote: 'Returned from Drawer' };
    if (!this.offlineQueue.refreshOnlineState()) {
      void this.offlineQueue.enqueue({
        kind: 'returnItem',
        itemId: itm.id,
        itemName: itm.name,
        request,
      });
      this.item.set({ ...itm, status: 0 });
      this.snackBar.open(`Offline: queued return for "${itm.name}".`, 'OK', { duration: 3000 });
      return;
    }

    this.checkoutLoadoutService.returnItem(itm.id, request).subscribe({
      next: (updated) => {
        this.hasMutated = true;
        this.item.set(updated);
        this.loadItemDetails(updated.id);
        this.snackBar.open(`Returned "${updated.name}" to home bin`, 'OK', { duration: 3000 });
      },
      error: (err) => {
        if (this.offlineQueue.isNetworkError(err)) {
          void this.offlineQueue.enqueue({
            kind: 'returnItem',
            itemId: itm.id,
            itemName: itm.name,
            request,
          });
          this.item.set({ ...itm, status: 0 });
          this.snackBar.open(`Offline: queued return for "${itm.name}".`, 'OK', { duration: 3000 });
          return;
        }
        this.snackBar.open(err?.error?.detail || 'Failed to return item', 'Close', {
          duration: 3000,
        });
      },
    });
  }

  onOpenCheckoutDialog(): void {
    const ref = this.dialog.open(CheckoutReturnDialogComponent, {
      width: '500px',
      maxWidth: '95vw',
      data: { item: this.item() },
    });

    ref.afterClosed().subscribe((changed) => {
      if (changed) {
        this.hasMutated = true;
        this.loadItemDetails(this.item().id);
      }
    });
  }

  onAdjustQty(delta: number): void {
    const itm = this.item();
    const nextQty = Math.max(0, itm.currentQuantity + delta);
    if (!this.offlineQueue.refreshOnlineState()) {
      void this.offlineQueue.enqueue({
        kind: 'adjustQuantity',
        itemId: itm.id,
        itemName: itm.name,
        request: { delta },
      });
      this.item.set({
        ...itm,
        currentQuantity: nextQty,
        isLowStock: itm.minQuantity !== null && nextQty <= itm.minQuantity,
      });
      this.customQtyInput = nextQty;
      this.snackBar.open(`Offline: queued quantity change for "${itm.name}".`, 'OK', {
        duration: 3000,
      });
      return;
    }

    this.itemService.adjustQuantity(itm.id, { delta }).subscribe({
      next: (updated) => {
        this.hasMutated = true;
        this.item.set(updated);
        this.customQtyInput = updated.currentQuantity;
      },
      error: (err) => {
        if (this.offlineQueue.isNetworkError(err)) {
          void this.offlineQueue.enqueue({
            kind: 'adjustQuantity',
            itemId: itm.id,
            itemName: itm.name,
            request: { delta },
          });
          this.item.set({
            ...itm,
            currentQuantity: nextQty,
            isLowStock: itm.minQuantity !== null && nextQty <= itm.minQuantity,
          });
          this.customQtyInput = nextQty;
          this.snackBar.open(`Offline: queued quantity change for "${itm.name}".`, 'OK', {
            duration: 3000,
          });
          return;
        }
        this.snackBar.open(err?.error?.detail || 'Failed to adjust quantity', 'Close', {
          duration: 3000,
        });
      },
    });
  }

  onSetQty(): void {
    const qty = Number(this.customQtyInput);
    if (Number.isNaN(qty) || qty < 0) return;

    const itm = this.item();
    if (!this.offlineQueue.refreshOnlineState()) {
      void this.offlineQueue.enqueue({
        kind: 'adjustQuantity',
        itemId: itm.id,
        itemName: itm.name,
        request: { absoluteQuantity: qty },
      });
      this.item.set({
        ...itm,
        currentQuantity: qty,
        isLowStock: itm.minQuantity !== null && qty <= itm.minQuantity,
      });
      this.editingQty.set(false);
      this.snackBar.open(`Offline: queued quantity update for "${itm.name}".`, 'OK', {
        duration: 3000,
      });
      return;
    }

    this.itemService.adjustQuantity(itm.id, { absoluteQuantity: qty }).subscribe({
      next: (updated) => {
        this.hasMutated = true;
        this.item.set(updated);
        this.editingQty.set(false);
      },
      error: (err) => {
        if (this.offlineQueue.isNetworkError(err)) {
          void this.offlineQueue.enqueue({
            kind: 'adjustQuantity',
            itemId: itm.id,
            itemName: itm.name,
            request: { absoluteQuantity: qty },
          });
          this.item.set({
            ...itm,
            currentQuantity: qty,
            isLowStock: itm.minQuantity !== null && qty <= itm.minQuantity,
          });
          this.editingQty.set(false);
          this.snackBar.open(`Offline: queued quantity update for "${itm.name}".`, 'OK', {
            duration: 3000,
          });
          return;
        }
        this.snackBar.open(err?.error?.detail || 'Failed to update quantity', 'Close', {
          duration: 3000,
        });
      },
    });
  }

  onOpenMaintenance(): void {
    const ref = this.dialog.open(MaintenanceDialogComponent, {
      width: '680px',
      maxWidth: '95vw',
      data: { item: this.item() } as MaintenanceDialogData,
    });

    ref.afterClosed().subscribe((changed) => {
      if (changed) {
        this.hasMutated = true;
        this.loadItemDetails(this.item().id);
      }
    });
  }

  onOpenAttachmentsManager(): void {
    const ref = this.dialog.open(ItemAttachmentsDialogComponent, {
      width: '720px',
      maxWidth: '96vw',
      data: { item: this.item() },
    });

    ref.afterClosed().subscribe(() => {
      this.hasMutated = true;
      this.authMediaService.invalidatePrefix(`/items/${this.item().id}/attachments`);
      this.loadItemDetails(this.item().id);
    });
  }

  onQuickPhotoSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;

    this.uploadingPhoto.set(true);
    this.attachmentService
      .uploadAttachment(this.item().id, file, {
        attachmentType: AttachmentTypes.Photo,
        isPrimaryPhoto: this.photoAttachments().length === 0,
      })
      .subscribe({
        next: (created) => {
          this.uploadingPhoto.set(false);
          this.hasMutated = true;
          input.value = '';
          this.selectedPhotoId.set(created.id);
          this.authMediaService.invalidatePrefix(`/items/${this.item().id}/attachments`);
          this.loadItemDetails(this.item().id);
          this.snackBar.open('Photo uploaded!', 'OK', { duration: 2500 });
        },
        error: (err) => {
          this.uploadingPhoto.set(false);
          this.snackBar.open(err?.error?.detail || 'Failed to upload photo', 'Close', {
            duration: 3500,
          });
        },
      });
  }

  selectHeroPhoto(attId: string): void {
    this.selectedPhotoId.set(attId);
  }

  getThumbnailUrl(attachmentId: string): string {
    return this.attachmentService.getAttachmentContentUrl(this.item().id, attachmentId, {
      thumbnail: true,
    });
  }

  toggleInlinePreview(att: ItemAttachmentDto): void {
    if (this.previewAttachment()?.id === att.id) {
      this.closeInlinePreview();
      return;
    }

    this.closeInlinePreview();
    this.previewAttachment.set(att);
    this.previewLoading.set(true);

    this.attachmentService.downloadAttachment(this.item().id, att.id, { inline: true }).subscribe({
      next: (blob) => {
        this.previewLoading.set(false);
        if (att.contentType.startsWith('text/')) {
          void blob.text().then((txt) => this.previewTextContent.set(txt));
          return;
        }
        const typedBlob =
          blob.type || !att.contentType ? blob : new Blob([blob], { type: att.contentType });
        const objectUrl = URL.createObjectURL(typedBlob);
        this.activePreviewObjectUrl = objectUrl;
        this.previewSafeUrl.set(this.sanitizer.bypassSecurityTrustResourceUrl(objectUrl));
      },
      error: () => {
        this.previewLoading.set(false);
        this.snackBar.open('Failed to load attachment preview.', 'Close', { duration: 3000 });
      },
    });
  }

  closeInlinePreview(): void {
    this.previewAttachment.set(null);
    this.previewSafeUrl.set(null);
    this.previewTextContent.set(null);
    this.revokePreviewObjectUrl();
  }

  downloadAttachment(att: ItemAttachmentDto): void {
    this.attachmentService.downloadAttachment(this.item().id, att.id).subscribe({
      next: (blob) => {
        const url = window.URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = att.fileName;
        document.body.appendChild(a);
        a.click();
        document.body.removeChild(a);
        window.URL.revokeObjectURL(url);
      },
    });
  }

  openChildItem(childId: string): void {
    this.closeInlinePreview();
    this.loadItemDetails(childId);
  }

  isPdfAttachment(att: ItemAttachmentDto): boolean {
    return (
      att.contentType.toLowerCase().includes('pdf') || att.fileName.toLowerCase().endsWith('.pdf')
    );
  }

  isImageAttachment(att: ItemAttachmentDto): boolean {
    return att.contentType.startsWith('image/') || att.attachmentType === AttachmentTypes.Photo;
  }

  getStatusLabel(status: ItemStatus): string {
    switch (status) {
      case ItemStatuses.InPlace:
        return 'In Place';
      case ItemStatuses.InUse:
        return 'In Use';
      case ItemStatuses.LoanedOut:
        return 'Loaned Out';
      case ItemStatuses.StagedToSell:
        return 'Staged to Sell';
      case ItemStatuses.StagedToDonate:
        return 'Staged to Donate';
      case ItemStatuses.Archived:
        return 'Archived';
      default:
        return 'Unknown';
    }
  }

  getArchetypeLabel(itemType: ItemType): string {
    switch (itemType) {
      case ItemTypes.Unique:
        return 'Unique';
      case ItemTypes.Quantity:
        return 'Quantity';
      case ItemTypes.Kit:
        return 'Kit';
      case ItemTypes.Nested:
        return 'Nested';
      default:
        return 'Item';
    }
  }

  getConditionLabel(cond: number): string {
    switch (cond) {
      case ItemConditions.New:
        return 'New';
      case ItemConditions.Excellent:
        return 'Excellent';
      case ItemConditions.Good:
        return 'Good';
      case ItemConditions.Fair:
        return 'Fair';
      case ItemConditions.Broken:
        return 'Broken';
      default:
        return 'Good';
    }
  }

  private revokePreviewObjectUrl(): void {
    if (this.activePreviewObjectUrl) {
      try {
        URL.revokeObjectURL(this.activePreviewObjectUrl);
      } catch {
        // Ignore cleanup error
      }
      this.activePreviewObjectUrl = null;
    }
  }
}
