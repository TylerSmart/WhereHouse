import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthMediaService } from '../../../core/services/media/auth-media.service';
import { AuthImageComponent } from './auth-image.component';

describe('AuthImageComponent', () => {
  let fixture: ComponentFixture<AuthImageComponent>;
  const mockMedia = {
    resolveUrl: vi.fn(),
  };

  beforeEach(async () => {
    vi.clearAllMocks();
    mockMedia.resolveUrl.mockReturnValue(of('blob:resolved-image'));

    await TestBed.configureTestingModule({
      imports: [AuthImageComponent],
      providers: [{ provide: AuthMediaService, useValue: mockMedia }],
    }).compileComponents();

    fixture = TestBed.createComponent(AuthImageComponent);
  });

  it('renders resolved image when src is valid', () => {
    fixture.componentRef.setInput('src', '/api/items/1/attachments/2/content?thumbnail=true');
    fixture.componentRef.setInput('alt', 'Drill photo');
    fixture.detectChanges();

    const img = fixture.nativeElement.querySelector('img') as HTMLImageElement | null;
    expect(img).toBeTruthy();
    expect(img?.src).toContain('blob:resolved-image');
  });

  it('renders fallback icon when media fails to resolve', () => {
    mockMedia.resolveUrl.mockReturnValue(of(null));
    fixture.componentRef.setInput('src', '/api/items/1/attachments/missing/content');
    fixture.componentRef.setInput('fallbackIcon', 'inventory_2');
    fixture.detectChanges();

    const img = fixture.nativeElement.querySelector('img');
    const icon = fixture.nativeElement.querySelector('mat-icon');
    expect(img).toBeNull();
    expect(icon?.textContent?.trim()).toBe('inventory_2');
  });
});
