import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { LocationNodeDto, LocationNodeTypes } from '../../../core/models/location.models';
import { LocationService } from '../../../core/services/location/location.service';
import { AuthMediaService } from '../../../core/services/media/auth-media.service';
import { LocationMapViewComponent } from './location-map-view.component';

describe('LocationMapViewComponent', () => {
  let fixture: ComponentFixture<LocationMapViewComponent>;
  let component: LocationMapViewComponent;
  let mockLocationService: {
    getCoverPhotoUrl: ReturnType<typeof vi.fn>;
    updateLocationPin: ReturnType<typeof vi.fn>;
  };

  const parentNode: LocationNodeDto = {
    id: 'parent-1',
    parentId: null,
    name: 'Garage Wall',
    description: null,
    nodeType: LocationNodeTypes.FixedLocation,
    shortCode: 'LOC-001',
    icon: 'garage',
    containerStyle: null,
    primaryColor: null,
    accentColor: null,
    colorLabel: null,
    isPrivate: false,
    ownerId: 'u1',
    fullPath: 'Garage Wall',
    breadcrumbs: [],
    childCount: 2,
    itemCount: 0,
    totalSubtreeItemCount: 3,
    createdAt: '2026-01-01T00:00:00Z',
    modifiedAt: '2026-01-01T00:00:00Z',
    coverAttachmentId: 'cov-1',
  };

  const pinnedChild: LocationNodeDto = {
    ...parentNode,
    id: 'child-1',
    parentId: 'parent-1',
    name: 'Top Shelf',
    shortCode: 'LOC-002',
    childCount: 0,
    itemCount: 3,
    totalSubtreeItemCount: 3,
    coverAttachmentId: null,
    mapPinX: 0.4,
    mapPinY: 0.25,
  };

  const unpinnedChild: LocationNodeDto = {
    ...pinnedChild,
    id: 'child-2',
    name: 'Red Tote',
    shortCode: 'BIN-001',
    nodeType: LocationNodeTypes.MovableContainer,
    mapPinX: null,
    mapPinY: null,
  };

  beforeEach(async () => {
    mockLocationService = {
      getCoverPhotoUrl: vi.fn().mockReturnValue('/api/locations/parent-1/cover-photo?inline=true'),
      updateLocationPin: vi
        .fn()
        .mockReturnValue(of({ ...unpinnedChild, mapPinX: 0.5, mapPinY: 0.5 })),
    };

    await TestBed.configureTestingModule({
      imports: [LocationMapViewComponent],
      providers: [
        { provide: LocationService, useValue: mockLocationService },
        { provide: AuthMediaService, useValue: { resolveUrl: () => of(null) } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(LocationMapViewComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('parentNode', parentNode);
    fixture.componentRef.setInput('childNodes', [pinnedChild, unpinnedChild]);
    fixture.detectChanges();
  });

  it('renders placed pins and emits navigateToChild on pin click in view mode', () => {
    const emitted: string[] = [];
    component.navigateToChild.subscribe((id) => emitted.push(id));

    const pinBtn = fixture.nativeElement.querySelector(
      '[data-testid="map-pin-LOC-002"]',
    ) as HTMLButtonElement;
    expect(pinBtn).toBeTruthy();
    expect(pinBtn.style.left).toBe('40%');
    expect(pinBtn.style.top).toBe('25%');

    pinBtn.click();
    expect(emitted).toEqual(['child-1']);
  });
});
