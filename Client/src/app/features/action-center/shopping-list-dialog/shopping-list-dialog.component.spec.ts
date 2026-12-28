import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ShoppingListDialogComponent } from './shopping-list-dialog.component';

describe('ShoppingListDialogComponent', () => {
  let fixture: ComponentFixture<ShoppingListDialogComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ShoppingListDialogComponent],
      providers: [
        { provide: MatDialogRef, useValue: { close: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
        {
          provide: MAT_DIALOG_DATA,
          useValue: {
            items: [
              {
                itemId: 'i1',
                shortCode: 'ITM-001',
                name: 'AA Batteries',
                currentQuantity: 2,
                minQuantity: 10,
                unit: 'pcs',
                retailer: 'Costco',
              },
              {
                itemId: 'i2',
                shortCode: 'ITM-002',
                name: 'Wood Glue',
                currentQuantity: 0,
                minQuantity: 2,
                unit: 'bottles',
                retailer: null,
              },
            ],
          },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(ShoppingListDialogComponent);
    fixture.detectChanges();
  });

  it('groups low stock items by retailer with general fallback last', () => {
    const headings = Array.from(fixture.nativeElement.querySelectorAll('.retailer-heading')).map(
      (el) => (el as HTMLElement).textContent ?? '',
    );
    expect(headings.length).toBe(2);
    expect(headings[0]).toContain('Costco');
    expect(headings[1]).toContain('General / Unspecified Store');
  });
});
