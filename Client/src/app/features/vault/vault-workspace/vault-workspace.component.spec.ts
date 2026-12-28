import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute } from '@angular/router';
import { of } from 'rxjs';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import {
  InsuranceClaimItemDto,
  InsuranceClaimPreviewDto,
} from '../../../core/models/insurance.models';
import {
  ImportResultDto,
  ImportRowActions,
  PortabilityEntityTypes,
  WhereHouseExportBundleDto,
} from '../../../core/models/intake-portability.models';
import { CategoryService } from '../../../core/services/category/category.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { InsuranceService } from '../../../core/services/insurance/insurance.service';
import { IntakePortabilityService } from '../../../core/services/intake-portability/intake-portability.service';
import { LocationService } from '../../../core/services/location/location.service';
import { VaultWorkspaceComponent } from './vault-workspace.component';

describe('VaultWorkspaceComponent', () => {
  let component: VaultWorkspaceComponent;
  let fixture: ComponentFixture<VaultWorkspaceComponent>;

  const mockItem: InsuranceClaimItemDto = {
    id: 'itm-1',
    shortCode: 'ITM-001',
    name: 'Sony 65-Inch OLED',
    categoryName: 'Electronics',
    brand: 'Sony',
    modelNumber: 'XR-65A80K',
    serialNumber: 'SN-998811',
    locationFullPath: 'Living Room',
    status: 0,
    condition: 0,
    quantity: 1,
    unit: null,
    purchaseDate: '2025-01-01T00:00:00Z',
    retailer: 'Best Buy',
    purchasePrice: 1700,
    estimatedReplacementValue: 1900,
    effectiveClaimValue: 1900,
    warrantyExpirationDate: null,
    photoCount: 2,
    receiptAndDocCount: 1,
  };

  const mockPreview: InsuranceClaimPreviewDto = {
    generatedAt: '2026-10-18T00:00:00Z',
    scopeDescription: 'All Locations',
    totalItemsCount: 1,
    totalQuantitySum: 1,
    totalPurchaseValue: 1700,
    totalReplacementValue: 1900,
    totalEffectiveClaimValue: 1900,
    totalPhotoCount: 2,
    totalReceiptAndDocCount: 1,
    items: [mockItem],
  };

  const mockInsuranceService = {
    getPreview: vi.fn(),
    exportZip: vi.fn(),
  };

  const mockIntakeService = {
    exportJsonBundle: vi.fn(),
    exportFullBackupZip: vi.fn(),
    exportCsv: vi.fn(),
    importJsonBundle: vi.fn(),
    importCsv: vi.fn(),
    importFullBackupZip: vi.fn(),
  };

  const mockLocationService = {
    getLocations: vi.fn(),
  };

  const mockCategoryService = {
    getCategories: vi.fn(),
  };

  const mockSnackBar = {
    open: vi.fn(),
  };

  const mockDialog = {
    open: vi.fn().mockReturnValue({
      afterClosed: () => of(false),
    }),
  };

  beforeEach(async () => {
    vi.clearAllMocks();
    mockInsuranceService.getPreview.mockReturnValue(of(mockPreview));
    mockInsuranceService.exportZip.mockReturnValue(
      of(new Blob(['zip-content'], { type: 'application/zip' })),
    );
    mockLocationService.getLocations.mockReturnValue(of([]));
    mockCategoryService.getCategories.mockReturnValue(of([]));

    window.URL.createObjectURL = vi.fn().mockReturnValue('blob:test');
    window.URL.revokeObjectURL = vi.fn();
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(vi.fn());

    await TestBed.configureTestingModule({
      imports: [VaultWorkspaceComponent],
      providers: [
        { provide: InsuranceService, useValue: mockInsuranceService },
        { provide: IntakePortabilityService, useValue: mockIntakeService },
        { provide: LocationService, useValue: mockLocationService },
        { provide: CategoryService, useValue: mockCategoryService },
        {
          provide: AuthService,
          useValue: {
            currentUser: () => ({
              id: 'u1',
              email: 'u1@example.com',
              username: 'u1',
              isAdmin: true,
              role: 'Admin',
            }),
          },
        },
        { provide: MatSnackBar, useValue: mockSnackBar },
        { provide: MatDialog, useValue: mockDialog },
        {
          provide: ActivatedRoute,
          useValue: {
            queryParamMap: of(new Map()),
          },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(VaultWorkspaceComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('creates and loads claim preview summary by default', () => {
    expect(component).toBeTruthy();
    expect(component.activeSection()).toBe('insurance');
    expect(mockInsuranceService.getPreview).toHaveBeenCalled();
    expect(component['preview']()?.totalEffectiveClaimValue).toBe(1900);
  });

  it('downloads insurance ZIP when downloadZip() is called', () => {
    component.downloadZip();
    expect(mockInsuranceService.exportZip).toHaveBeenCalled();
    expect(window.URL.createObjectURL).toHaveBeenCalled();
    expect(window.URL.revokeObjectURL).toHaveBeenCalledWith('blob:test');
  });

  it('exports JSON bundle and CSV files on portability section', () => {
    component.setSection('portability');
    const bundle: WhereHouseExportBundleDto = {
      formatVersion: '1.0',
      exportedAt: '2026-10-18T00:00:00Z',
      categories: [],
      locations: [],
      items: [],
    };
    mockIntakeService.exportJsonBundle.mockReturnValue(of(bundle));
    mockIntakeService.exportCsv.mockReturnValue(of('ShortCode,Name\nITM-001,Test'));

    component.onExportJson();
    expect(mockIntakeService.exportJsonBundle).toHaveBeenCalled();

    component.onExportCsv(PortabilityEntityTypes.Items);
    expect(mockIntakeService.exportCsv).toHaveBeenCalledWith(PortabilityEntityTypes.Items);

    mockIntakeService.exportFullBackupZip.mockReturnValue(
      of(new Blob(['zip-backup'], { type: 'application/zip' })),
    );
    component.onExportFullZip();
    expect(mockIntakeService.exportFullBackupZip).toHaveBeenCalled();
  });

  it('executes CSV dry-run preview and commit import', () => {
    component['rawContent'].set('Name\nTest Drill');
    const mockDryRun: ImportResultDto = {
      dryRun: true,
      totalRowsProcessed: 1,
      createdCount: 1,
      updatedCount: 0,
      skippedCount: 0,
      errorCount: 0,
      rows: [
        {
          rowNumber: 2,
          entityType: 'Item',
          identifier: 'ITM-001',
          name: 'Test Drill',
          action: ImportRowActions.Create,
          message: 'Will create item.',
        },
      ],
    };
    mockIntakeService.importCsv.mockReturnValue(of(mockDryRun));

    component.onRunDryRun();
    expect(component['canCommit']()).toBe(true);

    mockIntakeService.importCsv.mockReturnValue(of({ ...mockDryRun, dryRun: false, rows: [] }));
    component.onCommitImport();
    expect(component['hasImported']()).toBe(true);
  });
});
