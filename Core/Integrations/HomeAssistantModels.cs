namespace App.Core.Integrations;

public sealed record HomeAssistantNextMaintenanceDto(
    Guid ScheduleId,
    string Title,
    Guid ItemId,
    string ItemShortCode,
    string ItemName,
    DateTimeOffset NextDueAt,
    int DaysUntilDue
);

public sealed record HomeAssistantSummaryDto(
    int ActiveItemsCount,
    int CheckedOutCount,
    int StagedDeclutterCount,
    int OverdueLoansCount,
    int LowStockCount,
    int MaintenanceDueCount,
    int ExpiringCoverageCount,
    decimal TotalEstimatedValue,
    HomeAssistantNextMaintenanceDto? NextDueMaintenance,
    DateTimeOffset GeneratedAtUtc
);
