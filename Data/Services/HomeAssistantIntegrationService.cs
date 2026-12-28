using App.Core.ActionCenter;
using App.Core.Integrations;
using App.Core.Items;
using App.Core.Maintenance;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class HomeAssistantIntegrationService(
    AppDbContext dbContext,
    IActionCenterService actionCenterService,
    IMaintenanceService maintenanceService
) : IHomeAssistantIntegrationService
{
    public async Task<HomeAssistantSummaryDto> GetSummaryAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var overview = await actionCenterService.GetOverviewAsync(
            userId,
            coverageWindowDays: 30,
            cancellationToken: cancellationToken
        );

        var maintenanceSummary = await maintenanceService.GetSummaryAsync(
            userId,
            dueOnly: false,
            cancellationToken: cancellationToken
        );

        var allLocations = await dbContext
            .LocationNodes.AsNoTracking()
            .ToListAsync(cancellationToken);
        var accessibleLocationIds = ItemAccessHelper.ComputeAccessibleLocationIds(
            allLocations,
            userId
        );

        var nonArchivedItems = await dbContext
            .InventoryItems.AsNoTracking()
            .Where(i => i.Status != ItemStatus.Archived)
            .Select(i => new
            {
                i.IsPrivate,
                i.OwnerId,
                i.SharedWithUserIdsJson,
                i.HomeLocationId,
                i.Status,
                i.EstimatedReplacementValue,
                i.PurchasePrice,
            })
            .ToListAsync(cancellationToken);

        var accessibleItems = nonArchivedItems
            .Where(i =>
                ItemAccessHelper.IsItemDirectlyAccessible(
                    i.IsPrivate,
                    i.OwnerId,
                    i.SharedWithUserIdsJson,
                    userId
                )
                && (
                    !i.HomeLocationId.HasValue
                    || accessibleLocationIds.Contains(i.HomeLocationId.Value)
                )
            )
            .ToList();

        var activeCount = accessibleItems.Count;
        var checkedOutCount = accessibleItems.Count(i =>
            i.Status == ItemStatus.InUse || i.Status == ItemStatus.LoanedOut
        );
        var stagedCount = accessibleItems.Count(i =>
            i.Status == ItemStatus.StagedToSell || i.Status == ItemStatus.StagedToDonate
        );
        var totalValue = accessibleItems.Sum(i =>
            i.EstimatedReplacementValue ?? i.PurchasePrice ?? 0m
        );

        var nextDue = maintenanceSummary
            .Schedules.Where(s => s.IsActive)
            .OrderBy(s => s.NextDueAt)
            .Select(s => new HomeAssistantNextMaintenanceDto(
                s.Id,
                s.Title,
                s.ItemId,
                s.ItemShortCode,
                s.ItemName,
                s.NextDueAt,
                s.DaysUntilDue
            ))
            .FirstOrDefault();

        return new HomeAssistantSummaryDto(
            ActiveItemsCount: activeCount,
            CheckedOutCount: checkedOutCount,
            StagedDeclutterCount: stagedCount,
            OverdueLoansCount: overview.OverdueLoansCount,
            LowStockCount: overview.LowStockCount,
            MaintenanceDueCount: overview.MaintenanceDueCount,
            ExpiringCoverageCount: overview.ExpiringCoverageCount,
            TotalEstimatedValue: totalValue,
            NextDueMaintenance: nextDue,
            GeneratedAtUtc: DateTimeOffset.UtcNow
        );
    }
}
