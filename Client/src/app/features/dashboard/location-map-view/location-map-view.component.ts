import {
  Component,
  ElementRef,
  computed,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatChipsModule } from '@angular/material/chips';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { LocationNodeDto, LocationNodeTypes } from '../../../core/models/location.models';
import { LocationService } from '../../../core/services/location/location.service';
import { AuthImageComponent } from '../../../shared/components/auth-image/auth-image.component';

/** Interactive 2D photo pinboard mapping child shelves, cabinets, and containers over a parent cover photo. */
@Component({
  selector: 'app-location-map-view',
  templateUrl: './location-map-view.component.html',
  styleUrl: './location-map-view.component.scss',
  imports: [
    MatButtonModule,
    MatChipsModule,
    MatIconModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
    AuthImageComponent,
  ],
})
export class LocationMapViewComponent {
  private readonly locationService = inject(LocationService);
  private readonly snackBar = inject(MatSnackBar);

  readonly parentNode = input.required<LocationNodeDto>();
  readonly childNodes = input<LocationNodeDto[]>([]);
  readonly highlightNodeId = input<string | null>(null);

  readonly navigateToChild = output<string>();
  readonly pinsChanged = output<LocationNodeDto>();

  readonly stageRef = viewChild<ElementRef<HTMLElement>>('mapStage');

  protected readonly LocationNodeTypes = LocationNodeTypes;
  protected readonly editMode = signal<boolean>(false);
  protected readonly selectedChildToPlaceId = signal<string | null>(null);
  protected readonly savingPin = signal<boolean>(false);
  protected readonly draggingNodeId = signal<string | null>(null);
  protected readonly dragPreviewPos = signal<{ x: number; y: number } | null>(null);

  private didDragMove = false;

  protected readonly coverPhotoUrl = computed(() =>
    this.locationService.getCoverPhotoUrl(
      this.parentNode().id,
      false,
      this.parentNode().coverAttachmentId,
    ),
  );

  protected readonly pinnedChildren = computed(() =>
    this.childNodes().filter(
      (c) =>
        c.mapPinX !== null &&
        c.mapPinX !== undefined &&
        c.mapPinY !== null &&
        c.mapPinY !== undefined,
    ),
  );

  protected readonly unpinnedChildren = computed(() =>
    this.childNodes().filter(
      (c) =>
        c.mapPinX === null ||
        c.mapPinX === undefined ||
        c.mapPinY === null ||
        c.mapPinY === undefined,
    ),
  );

  toggleEditMode(): void {
    const next = !this.editMode();
    this.editMode.set(next);
    if (next) {
      const current = this.selectedChildToPlaceId();
      if (!current || !this.childNodes().some((c) => c.id === current)) {
        const firstTarget = this.unpinnedChildren()[0] ?? this.childNodes()[0] ?? null;
        this.selectedChildToPlaceId.set(firstTarget?.id ?? null);
      }
    } else {
      this.draggingNodeId.set(null);
      this.dragPreviewPos.set(null);
    }
  }

  selectTargetForPlacement(nodeId: string): void {
    this.selectedChildToPlaceId.set(nodeId);
  }

  getPinXPercent(node: LocationNodeDto): number {
    if (this.draggingNodeId() === node.id && this.dragPreviewPos()) {
      return this.dragPreviewPos()!.x * 100;
    }
    return (node.mapPinX ?? 0.5) * 100;
  }

  getPinYPercent(node: LocationNodeDto): number {
    if (this.draggingNodeId() === node.id && this.dragPreviewPos()) {
      return this.dragPreviewPos()!.y * 100;
    }
    return (node.mapPinY ?? 0.5) * 100;
  }

  getNodeDisplayCount(node: LocationNodeDto): number {
    return node.totalSubtreeItemCount ?? node.itemCount ?? 0;
  }

  onStageClick(event: MouseEvent): void {
    if (!this.editMode() || this.savingPin()) {
      return;
    }
    const targetEl = event.target as HTMLElement;
    if (targetEl.closest('.map-pin-btn')) {
      return;
    }
    const targetId = this.selectedChildToPlaceId();
    if (!targetId) {
      this.snackBar.open('Select a shelf, rack, or container pill first to place its pin.', 'OK', {
        duration: 2800,
      });
      return;
    }

    const coords = this.computeNormalizedCoords(event.clientX, event.clientY);
    if (!coords) {
      return;
    }

    this.savePin(targetId, coords.x, coords.y, () => {
      const nextUnpinned = this.unpinnedChildren().find((c) => c.id !== targetId);
      if (nextUnpinned) {
        this.selectedChildToPlaceId.set(nextUnpinned.id);
      }
    });
  }

  onStageKeydown(event: Event): void {
    if (!this.editMode() || this.savingPin()) {
      return;
    }
    const targetId = this.selectedChildToPlaceId();
    if (!targetId) {
      return;
    }
    event.preventDefault();
    this.savePin(targetId, 0.5, 0.5, () => {
      const nextUnpinned = this.unpinnedChildren().find((c) => c.id !== targetId);
      if (nextUnpinned) {
        this.selectedChildToPlaceId.set(nextUnpinned.id);
      }
    });
  }

  onPinClick(event: MouseEvent, node: LocationNodeDto): void {
    event.stopPropagation();
    if (this.didDragMove) {
      this.didDragMove = false;
      return;
    }

    if (this.editMode()) {
      this.selectedChildToPlaceId.set(node.id);
      return;
    }

    this.navigateToChild.emit(node.id);
  }

  onPinPointerDown(event: PointerEvent, node: LocationNodeDto): void {
    if (!this.editMode() || this.savingPin()) {
      return;
    }
    event.stopPropagation();
    this.didDragMove = false;
    this.draggingNodeId.set(node.id);
    this.selectedChildToPlaceId.set(node.id);
    this.dragPreviewPos.set({
      x: node.mapPinX ?? 0.5,
      y: node.mapPinY ?? 0.5,
    });
    (event.currentTarget as HTMLElement | null)?.setPointerCapture?.(event.pointerId);
  }

  onPinPointerMove(event: PointerEvent, node: LocationNodeDto): void {
    if (!this.editMode() || this.draggingNodeId() !== node.id) {
      return;
    }
    const coords = this.computeNormalizedCoords(event.clientX, event.clientY);
    if (!coords) {
      return;
    }
    this.didDragMove = true;
    this.dragPreviewPos.set(coords);
  }

  onPinPointerUp(event: PointerEvent, node: LocationNodeDto): void {
    if (!this.editMode() || this.draggingNodeId() !== node.id) {
      return;
    }
    const finalPos = this.dragPreviewPos();
    this.draggingNodeId.set(null);
    this.dragPreviewPos.set(null);
    (event.currentTarget as HTMLElement | null)?.releasePointerCapture?.(event.pointerId);

    if (this.didDragMove && finalPos) {
      this.savePin(node.id, finalPos.x, finalPos.y);
    }
  }

  unpinNode(event: MouseEvent, node: LocationNodeDto): void {
    event.stopPropagation();
    if (this.savingPin()) {
      return;
    }
    this.savingPin.set(true);
    this.locationService.updateLocationPin(node.id, { mapPinX: null, mapPinY: null }).subscribe({
      next: (updated) => {
        this.savingPin.set(false);
        this.pinsChanged.emit(updated);
        this.snackBar.open(`Removed pin for "${updated.name}".`, 'OK', { duration: 2500 });
      },
      error: (err) => {
        this.savingPin.set(false);
        this.snackBar.open(err?.error?.detail || 'Failed to remove pin.', 'Close', {
          duration: 3500,
        });
      },
    });
  }

  private savePin(nodeId: string, x: number, y: number, onSuccess?: () => void): void {
    this.savingPin.set(true);
    this.locationService.updateLocationPin(nodeId, { mapPinX: x, mapPinY: y }).subscribe({
      next: (updated) => {
        this.savingPin.set(false);
        this.pinsChanged.emit(updated);
        onSuccess?.();
      },
      error: (err) => {
        this.savingPin.set(false);
        this.snackBar.open(err?.error?.detail || 'Failed to save pin position.', 'Close', {
          duration: 3500,
        });
      },
    });
  }

  private computeNormalizedCoords(
    clientX: number,
    clientY: number,
  ): { x: number; y: number } | null {
    const stageEl = this.stageRef()?.nativeElement;
    if (!stageEl) {
      return null;
    }
    const rect = stageEl.getBoundingClientRect();
    if (rect.width <= 0 || rect.height <= 0) {
      return null;
    }
    const clamp = (v: number) => Math.max(0.02, Math.min(0.98, Math.round(v * 1000) / 1000));
    return {
      x: clamp((clientX - rect.left) / rect.width),
      y: clamp((clientY - rect.top) / rect.height),
    };
  }
}
