import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSnackBar } from '@angular/material/snack-bar';
import { LowStockItemAlertDto } from '../../../core/models/action-center.models';

export interface ShoppingListDialogData {
  items: LowStockItemAlertDto[];
}

interface ShoppingListRow {
  item: LowStockItemAlertDto;
  retailer: string;
  buyQty: number;
  checked: boolean;
}

interface RetailerGroup {
  retailer: string;
  rows: ShoppingListRow[];
}

/** Modal generating a retailer-grouped restock shopping list with Markdown/Text copy and CSV export. */
@Component({
  selector: 'app-shopping-list-dialog',
  templateUrl: './shopping-list-dialog.component.html',
  styleUrl: './shopping-list-dialog.component.scss',
  imports: [
    FormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatFormFieldModule,
    MatInputModule,
    MatButtonModule,
    MatIconModule,
    MatCheckboxModule,
  ],
})
export class ShoppingListDialogComponent {
  protected readonly data = inject<ShoppingListDialogData>(MAT_DIALOG_DATA);
  protected readonly dialogRef = inject(MatDialogRef<ShoppingListDialogComponent>);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly rows = signal<ShoppingListRow[]>(
    this.data.items.map((item) => ({
      item,
      retailer: item.retailer?.trim() || 'General / Unspecified Store',
      buyQty: Math.max(1, Math.ceil((item.minQuantity - item.currentQuantity) * 100) / 100),
      checked: true,
    })),
  );

  protected readonly groupedByRetailer = computed<RetailerGroup[]>(() => {
    const groups = new Map<string, ShoppingListRow[]>();
    for (const row of this.rows()) {
      const list = groups.get(row.retailer) ?? [];
      list.push(row);
      groups.set(row.retailer, list);
    }

    return Array.from(groups.entries())
      .sort(([a], [b]) => {
        if (a === 'General / Unspecified Store') return 1;
        if (b === 'General / Unspecified Store') return -1;
        return a.localeCompare(b);
      })
      .map(([retailer, list]) => ({ retailer, rows: list }));
  });

  protected readonly selectedCount = computed(() => this.rows().filter((r) => r.checked).length);

  toggleRow(itemId: string, checked: boolean): void {
    this.rows.update((list) => list.map((r) => (r.item.itemId === itemId ? { ...r, checked } : r)));
  }

  updateBuyQty(itemId: string, rawVal: string | number): void {
    const parsed = Math.max(0.01, Number(rawVal) || 1);
    this.rows.update((list) =>
      list.map((r) => (r.item.itemId === itemId ? { ...r, buyQty: parsed } : r)),
    );
  }

  async copyMarkdown(): Promise<void> {
    const lines: string[] = ['# WhereHouse Restock Shopping List', ''];
    for (const group of this.groupedByRetailer()) {
      const selected = group.rows.filter((r) => r.checked);
      if (selected.length === 0) continue;
      lines.push(`## ${group.retailer}`);
      for (const r of selected) {
        const unit = r.item.unit ? ` ${r.item.unit}` : '';
        lines.push(
          `- [ ] **${r.item.name}** (\`${r.item.shortCode}\`) — Buy **${r.buyQty}${unit}** _(have ${r.item.currentQuantity} / min ${r.item.minQuantity}${unit})_`,
        );
      }
      lines.push('');
    }
    await this.writeClipboard(lines.join('\n'), 'Copied Markdown shopping list!');
  }

  async copyPlainText(): Promise<void> {
    const lines: string[] = ['WHEREHOUSE RESTOCK SHOPPING LIST', ''];
    for (const group of this.groupedByRetailer()) {
      const selected = group.rows.filter((r) => r.checked);
      if (selected.length === 0) continue;
      lines.push(`[${group.retailer}]`);
      for (const r of selected) {
        const unit = r.item.unit ? ` ${r.item.unit}` : '';
        lines.push(`* ${r.item.name} (${r.item.shortCode}): Buy ${r.buyQty}${unit}`);
      }
      lines.push('');
    }
    await this.writeClipboard(lines.join('\n'), 'Copied plain text shopping list!');
  }

  downloadCsv(): void {
    const header = ['Retailer', 'ShortCode', 'Name', 'BuyQty', 'Unit', 'CurrentQty', 'MinQty'];
    const csvRows = [header.join(',')];
    for (const r of this.rows()) {
      if (!r.checked) continue;
      csvRows.push(
        [
          r.retailer,
          r.item.shortCode,
          r.item.name,
          String(r.buyQty),
          r.item.unit ?? '',
          String(r.item.currentQuantity),
          String(r.item.minQuantity),
        ]
          .map((cell) => `"${cell.replaceAll('"', '""')}"`)
          .join(','),
      );
    }

    const blob = new Blob([csvRows.join('\r\n')], { type: 'text/csv;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = `wherehouse-shopping-list-${new Date().toISOString().slice(0, 10)}.csv`;
    link.click();
    URL.revokeObjectURL(url);
    this.snackBar.open('Downloaded CSV shopping list.', 'OK', { duration: 2500 });
  }

  private async writeClipboard(text: string, message: string): Promise<void> {
    try {
      if (navigator.clipboard?.writeText) {
        await navigator.clipboard.writeText(text);
        this.snackBar.open(message, 'OK', { duration: 2500 });
      }
    } catch {
      this.snackBar.open('Unable to access clipboard in this browser.', 'Close', {
        duration: 3000,
      });
    }
  }
}
