import { TestBed } from '@angular/core/testing';
import { LocationNodeTypes } from '../../models/location.models';
import { ShellCoordinatorService } from './shell-coordinator.service';

describe('ShellCoordinatorService', () => {
  let service: ShellCoordinatorService;

  beforeEach(() => {
    TestBed.configureTestingModule({});
    service = TestBed.inject(ShellCoordinatorService);
  });

  it('should compute alert count from overview', () => {
    expect(service.actionCenterAlertCount()).toBe(0);

    service.actionCenterOverview.set({
      totalAlertsCount: 5,
      outOfPlaceCount: 1,
      activeLoansCount: 2,
      overdueLoansCount: 1,
      maintenanceDueCount: 1,
      maintenanceOverdueCount: 0,
      expiringCoverageCount: 0,
      lowStockCount: 0,
      outOfPlaceItems: [],
      externalLoans: [],
      dueMaintenanceSchedules: [],
      expiringCoverages: [],
      lowStockItems: [],
    });

    expect(service.actionCenterAlertCount()).toBe(5);
  });

  it('should toggle sidebar state and emit shell requests', () => {
    const emittedLocations: string[] = [];
    const emittedCreateTypes: number[] = [];

    service.selectLocationRequested$.subscribe((id) => emittedLocations.push(id));
    service.openCreateLocationRequested$.subscribe((nodeType) => emittedCreateTypes.push(nodeType));

    const initialSidebar = service.sidebarOpen();
    service.toggleSidebar();
    expect(service.sidebarOpen()).toBe(!initialSidebar);

    service.selectLocation('loc-1');
    expect(service.activeLocationId()).toBe('loc-1');
    expect(emittedLocations).toEqual(['loc-1']);

    service.openCreateLocation(LocationNodeTypes.FixedLocation);
    expect(emittedCreateTypes).toEqual([LocationNodeTypes.FixedLocation]);
  });
});
