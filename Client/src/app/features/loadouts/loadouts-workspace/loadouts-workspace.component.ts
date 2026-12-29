import { DatePipe } from '@angular/common';
import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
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
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  ConfirmDialogComponent,
  ConfirmDialogData,
} from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import {
  CheckoutLoadoutRequest,
  CreateLoadoutRequest,
  LoadoutDto,
  LoadoutStatuses,
  PackBackLoadoutItemEntry,
  PackBackLoadoutRequest,
  UpsertLoadoutItemRequest,
} from '../../../core/models/checkout-loadout.models';
import { ItemDto, ItemStatuses, ItemTypes } from '../../../core/models/item.models';
import { AttachmentService } from '../../../core/services/attachment/attachment.service';
import { CheckoutLoadoutService } from '../../../core/services/checkout-loadout/checkout-loadout.service';
import { ItemService } from '../../../core/services/item/item.service';
import { ShellCoordinatorService } from '../../../core/services/shell/shell-coordinator.service';
import { AuthImageComponent } from '../../../shared/components/auth-image/auth-image.component';
import {
  SearchableSelectComponent,
  SearchableSelectOption,
} from '../../../shared/components/searchable-select/searchable-select.component';

export type LoadoutsWorkspaceTab = 'loadouts' | 'cart' | 'loans';

/** Routed workspace for reusable loadout templates, ad-hoc project cart, and active loans. */
@Component({
  selector: 'app-loadouts-workspace',
  templateUrl: './loadouts-workspace.component.html',
  styleUrl: './loadouts-workspace.component.scss',
  imports: [
    FormsModule,
    DatePipe,
    RouterLink,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatButtonModule,
    MatCardModule,
    MatCheckboxModule,
    MatIconModule,
    MatDividerModule,
    MatExpansionModule,
    MatProgressSpinnerModule,
    MatSlideToggleModule,
    MatTabsModule,
    AuthImageComponent,
    SearchableSelectComponent,
  ],
})
export class LoadoutsWorkspaceComponent implements OnInit {
  private readonly checkoutLoadoutService = inject(CheckoutLoadoutService);
  private readonly attachmentService = inject(AttachmentService);
  private readonly itemService = inject(ItemService);
  private readonly shellCoordinator = inject(ShellCoordinatorService);
  private readonly dialog = inject(MatDialog);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);

  readonly loadoutStatuses = LoadoutStatuses;
  readonly itemStatuses = ItemStatuses;
  readonly itemTypes = ItemTypes;

  readonly activeTab = signal<LoadoutsWorkspaceTab>('loadouts');
  readonly submitting = signal(false);
  readonly loadingLoadouts = signal(false);
  readonly loadingLoans = signal(false);
  readonly loadouts = signal<LoadoutDto[]>([]);
  readonly activeLoans = signal<ItemDto[]>([]);
  readonly cartItems = this.checkoutLoadoutService.cartItems;
  readonly availableItems = computed(() => this.shellCoordinator.allItems());
  readonly itemOptions = computed<SearchableSelectOption<string>[]>(() =>
    this.availableItems().map((itm) => ({
      value: itm.id,
      label: `[${itm.shortCode}] ${itm.name}`,
      sublabel: itm.homeLocationFullPath || 'Unassigned',
    })),
  );

  readonly creatingNew = signal(false);
  newLoadoutName = '';
  newLoadoutDesc = '';
  selectedItemIds: string[] = [];

  readonly activePackBackLoadoutId = signal<string | null>(null);
  readonly packBackEntries = signal<
    {
      itemId: string;
      itemName: string;
      isReturned: boolean;
      quantityUsed: number;
      quantityCheckedOut: number;
      isConsumable: boolean;
      isQuantity: boolean;
    }[]
  >([]);

  cartProjectNote = '';
  loansOnlyFilter = false;
  overdueOnlyFilter = false;

  ngOnInit(): void {
    let loadedLoansForTab = false;
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const tabParam = params.get('tab');
      if (tabParam === 'cart' || tabParam === 'loans' || tabParam === 'loadouts') {
        this.activeTab.set(tabParam);
        if (tabParam === 'loans') {
          loadedLoansForTab = true;
          this.loadActiveLoans();
        }
      }
    });

    if (this.availableItems().length === 0) {
      this.itemService.getItems().subscribe({
        next: (items) => this.shellCoordinator.allItems.set(items),
        error: () => {
          // Non-fatal if item list loads empty
        },
      });
    }

    this.loadLoadouts();
    if (!loadedLoansForTab) {
      this.loadActiveLoans();
    }
  }

  setActiveTab(tab: LoadoutsWorkspaceTab): void {
    this.activeTab.set(tab);
    if (tab === 'loans') {
      this.loadActiveLoans();
    }
    this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { tab },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  loadLoadouts(): void {
    this.loadingLoadouts.set(true);
    this.checkoutLoadoutService.getLoadouts().subscribe({
      next: (res) => {
        this.loadouts.set(res);
        this.loadingLoadouts.set(false);
      },
      error: () => {
        this.loadingLoadouts.set(false);
      },
    });
  }

  loadActiveLoans(): void {
    this.loadingLoans.set(true);
    this.checkoutLoadoutService
      .getActiveCheckouts(
        this.loansOnlyFilter ? true : undefined,
        this.overdueOnlyFilter ? true : undefined,
      )
      .subscribe({
        next: (items) => {
          this.activeLoans.set(items);
          this.loadingLoans.set(false);
        },
        error: () => {
          this.loadingLoans.set(false);
        },
      });
  }

  toggleCreatingNew(): void {
    this.creatingNew.update((open) => !open);
    this.newLoadoutName = '';
    this.newLoadoutDesc = '';
    this.selectedItemIds = [];
  }

  saveNewLoadout(): void {
    if (!this.newLoadoutName.trim() || this.submitting()) return;
    this.submitting.set(true);

    const items: UpsertLoadoutItemRequest[] = this.selectedItemIds.map((itemId) => {
      const found = this.availableItems().find((i) => i.id === itemId);
      return {
        itemId,
        requiredQuantity: 1,
        isConsumable: found?.itemType === ItemTypes.Quantity,
      };
    });

    const req: CreateLoadoutRequest = {
      name: this.newLoadoutName.trim(),
      description: this.newLoadoutDesc.trim() || null,
      items,
    };

    this.checkoutLoadoutService.createLoadout(req).subscribe({
      next: (created) => {
        this.submitting.set(false);
        this.creatingNew.set(false);
        this.snackBar.open(`Created loadout "${created.name}"`, 'OK', { duration: 3000 });
        this.loadLoadouts();
      },
      error: (err) => {
        this.submitting.set(false);
        this.snackBar.open(err.error?.detail || 'Failed to create loadout.', 'OK', {
          duration: 4000,
        });
      },
    });
  }

  deleteLoadout(id: string): void {
    if (this.submitting()) return;
    const name = this.loadouts().find((l) => l.id === id)?.name;
    this.dialog
      .open<ConfirmDialogComponent, ConfirmDialogData, boolean>(ConfirmDialogComponent, {
        width: '400px',
        data: {
          title: 'Delete Loadout',
          message: name
            ? `Delete loadout "${name}"?`
            : 'Are you sure you want to delete this loadout?',
          confirmText: 'Delete',
          isDestructive: true,
        },
      })
      .afterClosed()
      .subscribe((confirmed) => {
        if (!confirmed || this.submitting()) return;
        this.submitting.set(true);
        this.checkoutLoadoutService.deleteLoadout(id).subscribe({
          next: () => {
            this.submitting.set(false);
            this.snackBar.open('Loadout deleted', 'OK', { duration: 3000 });
            this.loadLoadouts();
          },
          error: () => {
            this.submitting.set(false);
          },
        });
      });
  }

  checkoutLoadout(loadout: LoadoutDto): void {
    if (this.submitting()) return;
    this.submitting.set(true);

    const req: CheckoutLoadoutRequest = {
      checkoutNote: loadout.description || null,
    };

    this.checkoutLoadoutService.checkoutLoadout(loadout.id, req).subscribe({
      next: (updated) => {
        this.submitting.set(false);
        this.snackBar.open(
          `Checked out ${updated.checkedOutItemCount} items for "${updated.name}"`,
          'OK',
          { duration: 3500 },
        );
        this.loadLoadouts();
        this.shellCoordinator.requestRefresh();
      },
      error: (err) => {
        this.submitting.set(false);
        this.snackBar.open(err.error?.detail || 'Failed to check out loadout.', 'OK', {
          duration: 4000,
        });
      },
    });
  }

  openPackBack(loadout: LoadoutDto): void {
    this.activePackBackLoadoutId.set(loadout.id);
    const entries = loadout.items.map((li) => ({
      itemId: li.itemId,
      itemName: li.itemName,
      isReturned: true,
      quantityUsed: 0,
      quantityCheckedOut: li.quantityCheckedOut,
      isConsumable: li.isConsumable,
      isQuantity: li.itemType === ItemTypes.Quantity,
    }));
    this.packBackEntries.set(entries);
  }

  submitPackBack(loadoutId: string): void {
    if (this.submitting()) return;
    this.submitting.set(true);

    const items: PackBackLoadoutItemEntry[] = this.packBackEntries().map((e) => ({
      itemId: e.itemId,
      isReturned: e.isReturned,
      quantityUsed: Number(e.quantityUsed) || 0,
    }));

    const req: PackBackLoadoutRequest = {
      items,
      returnNote: 'Returned via Pack-Back checklist',
    };

    this.checkoutLoadoutService.packBackLoadout(loadoutId, req).subscribe({
      next: (updated) => {
        this.submitting.set(false);
        this.activePackBackLoadoutId.set(null);
        this.snackBar.open(
          `Pack-back complete for "${updated.name}" (${updated.status === LoadoutStatuses.Ready ? 'All Items Returned' : 'Some Items Still In Use'})`,
          'OK',
          { duration: 4000 },
        );
        this.loadLoadouts();
        this.shellCoordinator.requestRefresh();
      },
      error: (err) => {
        this.submitting.set(false);
        this.snackBar.open(err.error?.detail || 'Failed to submit pack-back.', 'OK', {
          duration: 4000,
        });
      },
    });
  }

  groupedCartItems(): { locationFullPath: string; items: ItemDto[] }[] {
    const items = this.cartItems();
    const map = new Map<string, ItemDto[]>();

    for (const item of items) {
      const loc = item.homeLocationFullPath || 'Unassigned Location';
      if (!map.has(loc)) {
        map.set(loc, []);
      }
      map.get(loc)!.push(item);
    }

    return Array.from(map.entries())
      .sort(([a], [b]) => a.localeCompare(b))
      .map(([locationFullPath, groupItems]) => ({
        locationFullPath,
        items: groupItems,
      }));
  }

  removeFromCart(itemId: string): void {
    this.checkoutLoadoutService.removeFromCart(itemId);
  }

  clearCart(): void {
    this.checkoutLoadoutService.clearCart();
  }

  checkoutCart(): void {
    const items = this.cartItems();
    if (items.length === 0 || this.submitting()) return;
    this.submitting.set(true);

    this.checkoutLoadoutService
      .batchCheckout({
        itemIds: items.map((i) => i.id),
        projectOrNote: this.cartProjectNote.trim() || 'Project Cart Checkout',
      })
      .subscribe({
        next: (res) => {
          this.submitting.set(false);
          this.checkoutLoadoutService.clearCart();
          this.snackBar.open(
            `Checked out ${res.processedCount} items from your project cart!`,
            'OK',
            { duration: 3500 },
          );
          this.router.navigate(['/dashboard'], {
            queryParams: this.shellCoordinator.activeLocationId()
              ? { nodeId: this.shellCoordinator.activeLocationId() }
              : {},
          });
        },
        error: (err) => {
          this.submitting.set(false);
          this.snackBar.open(err.error?.detail || 'Failed to check out cart.', 'OK', {
            duration: 4000,
          });
        },
      });
  }

  saveCartAsLoadout(): void {
    const items = this.cartItems();
    if (items.length === 0) return;

    this.creatingNew.set(true);
    this.newLoadoutName = this.cartProjectNote.trim() || 'Project Loadout';
    this.selectedItemIds = items.map((i) => i.id);
    this.setActiveTab('loadouts');
  }

  returnLoanItem(item: ItemDto): void {
    if (this.submitting()) return;
    this.submitting.set(true);

    this.checkoutLoadoutService
      .returnItem(item.id, { returnNote: 'Returned from active loans view' })
      .subscribe({
        next: (ret) => {
          this.submitting.set(false);
          this.snackBar.open(`Returned "${ret.name}" to ${ret.homeLocationName || 'home'}`, 'OK', {
            duration: 3000,
          });
          this.loadActiveLoans();
          this.shellCoordinator.requestRefresh();
        },
        error: (err) => {
          this.submitting.set(false);
          this.snackBar.open(err.error?.detail || 'Failed to return item.', 'OK', {
            duration: 4000,
          });
        },
      });
  }

  getItemThumbnailUrl(itemId: string, attachmentId?: string | null): string | null {
    if (!attachmentId) {
      return null;
    }
    return this.attachmentService.getAttachmentContentUrl(itemId, attachmentId, {
      thumbnail: true,
    });
  }
}
