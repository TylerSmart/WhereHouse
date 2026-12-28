import { ComponentFixture, TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it } from 'vitest';
import { CameraBarcodeScannerComponent } from './camera-barcode-scanner.component';

describe('CameraBarcodeScannerComponent', () => {
  let fixture: ComponentFixture<CameraBarcodeScannerComponent>;
  let component: CameraBarcodeScannerComponent;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CameraBarcodeScannerComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(CameraBarcodeScannerComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('degrades gracefully when camera API is unavailable in test environment', () => {
    expect(component).toBeTruthy();
    const errEl = fixture.nativeElement.querySelector('.camera-error');
    expect(errEl).toBeTruthy();
  });

  it('emits closed event when close button is clicked', () => {
    let closedCount = 0;
    component.closed.subscribe(() => {
      closedCount++;
    });

    const closeBtn = fixture.nativeElement.querySelector(
      'button[aria-label="Close Camera"]',
    ) as HTMLButtonElement;
    closeBtn.click();
    expect(closedCount).toBe(1);
  });
});
