import { HttpClient } from '@angular/common/http';
import { DestroyRef, Service, inject } from '@angular/core';
import { Observable, catchError, finalize, map, of, shareReplay } from 'rxjs';

/** Fetches authenticated API media blobs via HttpClient (with Bearer auth & SW cache) and caches Object URLs. */
@Service()
export class AuthMediaService {
  private readonly http = inject(HttpClient, { optional: true });
  private readonly destroyRef = inject(DestroyRef);

  private readonly objectUrlCache = new Map<string, string>();
  private readonly inFlightRequests = new Map<string, Observable<string | null>>();

  constructor() {
    this.destroyRef.onDestroy(() => {
      this.clearCache();
    });
  }

  resolveUrl(url: string | null | undefined): Observable<string | null> {
    if (!url || !url.trim()) {
      return of(null);
    }

    const trimmed = url.trim();
    if (
      trimmed.startsWith('blob:') ||
      trimmed.startsWith('data:') ||
      trimmed.startsWith('/branding/') ||
      trimmed.startsWith('/icons/')
    ) {
      return of(trimmed);
    }

    const cached = this.objectUrlCache.get(trimmed);
    if (cached) {
      return of(cached);
    }

    if (!this.http || typeof URL === 'undefined' || typeof URL.createObjectURL !== 'function') {
      return of(null);
    }

    const existing = this.inFlightRequests.get(trimmed);
    if (existing) {
      return existing;
    }

    const req$ = this.http.get(trimmed, { responseType: 'blob' }).pipe(
      map((blob) => {
        if (!blob || blob.size === 0) {
          return null;
        }
        const objectUrl = URL.createObjectURL(blob);
        this.rememberUrl(trimmed, objectUrl);
        return objectUrl;
      }),
      catchError(() => of(null)),
      finalize(() => {
        this.inFlightRequests.delete(trimmed);
      }),
      shareReplay(1),
    );

    this.inFlightRequests.set(trimmed, req$);
    return req$;
  }

  invalidatePrefix(urlPrefix: string): void {
    for (const [key, objUrl] of this.objectUrlCache.entries()) {
      if (key.includes(urlPrefix)) {
        try {
          URL.revokeObjectURL(objUrl);
        } catch {
          // Ignore revoke error
        }
        this.objectUrlCache.delete(key);
      }
    }
  }

  clearCache(): void {
    for (const objUrl of this.objectUrlCache.values()) {
      try {
        URL.revokeObjectURL(objUrl);
      } catch {
        // Ignore revoke error
      }
    }
    this.objectUrlCache.clear();
    this.inFlightRequests.clear();
  }

  private rememberUrl(key: string, objectUrl: string): void {
    if (this.objectUrlCache.size >= 300) {
      const oldest = this.objectUrlCache.keys().next().value;
      if (oldest) {
        const oldUrl = this.objectUrlCache.get(oldest);
        this.objectUrlCache.delete(oldest);
        if (oldUrl) {
          try {
            URL.revokeObjectURL(oldUrl);
          } catch {
            // Ignore revoke error
          }
        }
      }
    }
    this.objectUrlCache.set(key, objectUrl);
  }
}
