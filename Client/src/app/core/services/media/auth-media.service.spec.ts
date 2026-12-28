import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { beforeEach, afterEach, describe, expect, it, vi } from 'vitest';
import { AuthMediaService } from './auth-media.service';

describe('AuthMediaService', () => {
  let service: AuthMediaService;
  let httpTesting: HttpTestingController;

  beforeEach(() => {
    window.URL.createObjectURL = vi.fn().mockReturnValue('blob:mock-media-1');
    window.URL.revokeObjectURL = vi.fn();

    TestBed.configureTestingModule({
      providers: [AuthMediaService, provideHttpClient(), provideHttpClientTesting()],
    });

    service = TestBed.inject(AuthMediaService);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('fetches authenticated blob once and serves cached object URL on subsequent calls', () => {
    let firstResult: string | null = null;
    service.resolveUrl('/api/items/1/attachments/2/content?thumbnail=true').subscribe((url) => {
      firstResult = url;
    });

    const req = httpTesting.expectOne('/api/items/1/attachments/2/content?thumbnail=true');
    expect(req.request.method).toBe('GET');
    req.flush(new Blob(['webp-bytes'], { type: 'image/webp' }));

    expect(firstResult).toBe('blob:mock-media-1');

    let secondResult: string | null = null;
    service.resolveUrl('/api/items/1/attachments/2/content?thumbnail=true').subscribe((url) => {
      secondResult = url;
    });
    expect(secondResult).toBe('blob:mock-media-1');
  });

  it('returns null gracefully on HTTP failure', () => {
    let result: string | null = 'initial';
    service.resolveUrl('/api/items/1/attachments/missing/content').subscribe((url) => {
      result = url;
    });

    const req = httpTesting.expectOne('/api/items/1/attachments/missing/content');
    req.error(new ProgressEvent('error'), { status: 404, statusText: 'Not Found' });

    expect(result).toBeNull();
  });
});
