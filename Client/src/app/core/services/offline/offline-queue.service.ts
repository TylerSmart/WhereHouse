import { HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { Subject, firstValueFrom } from 'rxjs';
import { ReturnItemRequest } from '../../models/checkout-loadout.models';
import { AdjustItemQuantityRequest } from '../../models/item.models';
import { CheckoutLoadoutService } from '../checkout-loadout/checkout-loadout.service';
import { ItemService } from '../item/item.service';

export type OfflineMutationPayload =
  | {
      id: string;
      kind: 'adjustQuantity';
      itemId: string;
      itemName?: string;
      request: AdjustItemQuantityRequest;
      queuedAtIso: string;
    }
  | {
      id: string;
      kind: 'returnItem';
      itemId: string;
      itemName?: string;
      request: ReturnItemRequest;
      queuedAtIso: string;
    }
  | {
      id: string;
      kind: 'moveItem';
      itemId: string;
      itemName?: string;
      targetHomeLocationId: string | null;
      queuedAtIso: string;
    };

export type NewOfflineMutation =
  | {
      kind: 'adjustQuantity';
      itemId: string;
      itemName?: string;
      request: AdjustItemQuantityRequest;
    }
  | {
      kind: 'returnItem';
      itemId: string;
      itemName?: string;
      request: ReturnItemRequest;
    }
  | {
      kind: 'moveItem';
      itemId: string;
      itemName?: string;
      targetHomeLocationId: string | null;
    };

const IDB_NAME = 'wherehouse-offline-queue';
const IDB_VERSION = 1;
const IDB_STORE = 'mutations';
const FALLBACK_STORAGE_KEY = 'wherehouse.offline.mutations.v1';

@Injectable({
  providedIn: 'root',
})
export class OfflineQueueService {
  private readonly itemService = inject(ItemService);
  private readonly checkoutLoadoutService = inject(CheckoutLoadoutService);
  private readonly destroyRef = inject(DestroyRef);

  private readonly _isOnline = signal<boolean>(
    typeof navigator !== 'undefined' && typeof navigator.onLine === 'boolean'
      ? navigator.onLine
      : true,
  );
  private readonly _queuedMutations = signal<OfflineMutationPayload[]>([]);
  private readonly _isSyncing = signal<boolean>(false);
  private readonly _lastSyncError = signal<string | null>(null);
  private readonly _synced$ = new Subject<number>();

  readonly isOnline = this._isOnline.asReadonly();
  readonly queuedMutations = this._queuedMutations.asReadonly();
  readonly pendingCount = computed(() => this._queuedMutations().length);
  readonly isSyncing = this._isSyncing.asReadonly();
  readonly lastSyncError = this._lastSyncError.asReadonly();
  readonly synced$ = this._synced$.asObservable();

  constructor() {
    void this.loadInitialQueue();

    if (typeof window !== 'undefined' && typeof window.addEventListener === 'function') {
      const handleOnline = () => {
        this._isOnline.set(true);
        void this.syncNow();
      };
      const handleOffline = () => {
        this._isOnline.set(false);
      };

      window.addEventListener('online', handleOnline);
      window.addEventListener('offline', handleOffline);

      this.destroyRef.onDestroy(() => {
        window.removeEventListener('online', handleOnline);
        window.removeEventListener('offline', handleOffline);
        this._synced$.complete();
      });
    }
  }

  refreshOnlineState(): boolean {
    const online =
      typeof navigator !== 'undefined' && typeof navigator.onLine === 'boolean'
        ? navigator.onLine
        : true;
    this._isOnline.set(online);
    return online;
  }

  isNetworkError(err: unknown): boolean {
    if (!this.refreshOnlineState()) {
      return true;
    }

    if (err instanceof HttpErrorResponse) {
      return err.status === 0;
    }

    if (typeof err === 'object' && err !== null) {
      const candidate = err as { status?: unknown; message?: unknown; name?: unknown };
      if (candidate.status === 0) {
        return true;
      }

      if (typeof candidate.message === 'string') {
        const msg = candidate.message.toLowerCase();
        if (msg.includes('failed to fetch') || msg.includes('networkerror')) {
          return true;
        }
      }
    }

    return false;
  }

  async enqueue(mutation: NewOfflineMutation): Promise<OfflineMutationPayload> {
    const entry: OfflineMutationPayload = {
      ...mutation,
      id: this.generateId(),
      queuedAtIso: new Date().toISOString(),
    };

    const nextList = [...this._queuedMutations(), entry];
    this._queuedMutations.set(nextList);
    this._lastSyncError.set(null);
    await this.persistQueue(nextList);
    return entry;
  }

  async syncNow(): Promise<number> {
    if (this._isSyncing() || !this.refreshOnlineState()) {
      return 0;
    }

    const pending = this._queuedMutations();
    if (pending.length === 0) {
      return 0;
    }

    this._isSyncing.set(true);
    this._lastSyncError.set(null);

    let replayedCount = 0;
    const remaining = [...pending];

    try {
      while (remaining.length > 0 && this.refreshOnlineState()) {
        const head = remaining[0];
        try {
          await this.replaySingle(head);
          remaining.shift();
          replayedCount++;
          this._queuedMutations.set([...remaining]);
          await this.persistQueue(remaining);
        } catch (err) {
          if (this.isNetworkError(err)) {
            this._isOnline.set(false);
            this._lastSyncError.set('Still offline — remaining changes will retry later.');
            break;
          }

          // Drop unrecoverable server rejections (e.g. 404/409) after surfacing error
          remaining.shift();
          this._queuedMutations.set([...remaining]);
          await this.persistQueue(remaining);
          this._lastSyncError.set(
            `Skipped offline update for ${head.itemName ?? head.itemId}: server rejected change.`,
          );
        }
      }

      if (replayedCount > 0) {
        this._synced$.next(replayedCount);
      }

      return replayedCount;
    } finally {
      this._isSyncing.set(false);
    }
  }

  async clearQueue(): Promise<void> {
    this._queuedMutations.set([]);
    this._lastSyncError.set(null);
    await this.persistQueue([]);
  }

  private async replaySingle(entry: OfflineMutationPayload): Promise<void> {
    switch (entry.kind) {
      case 'adjustQuantity':
        await firstValueFrom(this.itemService.adjustQuantity(entry.itemId, entry.request));
        return;
      case 'returnItem':
        await firstValueFrom(this.checkoutLoadoutService.returnItem(entry.itemId, entry.request));
        return;
      case 'moveItem':
        await firstValueFrom(
          this.itemService.bulkUpdateItems({
            itemIds: [entry.itemId],
            updateHomeLocation: true,
            targetHomeLocationId: entry.targetHomeLocationId,
          }),
        );
        return;
    }
  }

  private generateId(): string {
    if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
      return crypto.randomUUID();
    }
    return `offline-${Date.now()}-${Math.random().toString(36).slice(2, 10)}`;
  }

  private async loadInitialQueue(): Promise<void> {
    try {
      const idbItems = await this.readFromIndexedDb();
      if (idbItems !== null) {
        this._queuedMutations.set(idbItems);
        return;
      }
    } catch {
      // Fallback below
    }

    try {
      if (typeof localStorage !== 'undefined' && typeof localStorage.getItem === 'function') {
        const raw = localStorage.getItem(FALLBACK_STORAGE_KEY);
        if (raw) {
          const parsed = JSON.parse(raw);
          if (Array.isArray(parsed)) {
            this._queuedMutations.set(parsed as OfflineMutationPayload[]);
          }
        }
      }
    } catch {
      // Ignore storage read errors
    }
  }

  private async persistQueue(items: OfflineMutationPayload[]): Promise<void> {
    try {
      if (typeof localStorage !== 'undefined' && typeof localStorage.setItem === 'function') {
        if (items.length === 0 && typeof localStorage.removeItem === 'function') {
          localStorage.removeItem(FALLBACK_STORAGE_KEY);
        } else {
          localStorage.setItem(FALLBACK_STORAGE_KEY, JSON.stringify(items));
        }
      }
    } catch {
      // Ignore localStorage quota failures
    }

    try {
      await this.writeToIndexedDb(items);
    } catch {
      // IndexedDB unavailable in headless tests/SSR
    }
  }

  private openDatabase(): Promise<IDBDatabase | null> {
    if (typeof indexedDB === 'undefined') {
      return Promise.resolve(null);
    }

    return new Promise((resolve, reject) => {
      try {
        const request = indexedDB.open(IDB_NAME, IDB_VERSION);
        request.onupgradeneeded = () => {
          const db = request.result;
          if (!db.objectStoreNames.contains(IDB_STORE)) {
            db.createObjectStore(IDB_STORE, { keyPath: 'id' });
          }
        };
        request.onsuccess = () => resolve(request.result);
        request.onerror = () => reject(request.error);
      } catch (err) {
        reject(err);
      }
    });
  }

  private async readFromIndexedDb(): Promise<OfflineMutationPayload[] | null> {
    const db = await this.openDatabase();
    if (!db) {
      return null;
    }

    return new Promise((resolve, reject) => {
      const tx = db.transaction(IDB_STORE, 'readonly');
      const store = tx.objectStore(IDB_STORE);
      const req = store.getAll();
      req.onsuccess = () => {
        const list = Array.isArray(req.result) ? (req.result as OfflineMutationPayload[]) : [];
        list.sort((a, b) => a.queuedAtIso.localeCompare(b.queuedAtIso));
        db.close();
        resolve(list);
      };
      req.onerror = () => {
        db.close();
        reject(req.error);
      };
    });
  }

  private async writeToIndexedDb(items: OfflineMutationPayload[]): Promise<void> {
    const db = await this.openDatabase();
    if (!db) {
      return;
    }

    return new Promise((resolve, reject) => {
      const tx = db.transaction(IDB_STORE, 'readwrite');
      const store = tx.objectStore(IDB_STORE);
      store.clear();
      for (const item of items) {
        store.put(item);
      }
      tx.oncomplete = () => {
        db.close();
        resolve();
      };
      tx.onerror = () => {
        db.close();
        reject(tx.error);
      };
    });
  }
}
