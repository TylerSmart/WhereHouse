using System.ComponentModel.DataAnnotations;
using App.Core.Attachments;
using App.Core.Categories;
using App.Core.Items;
using App.Core.Locations;
using App.Core.Maintenance;
using App.Core.QrCodes;

namespace App.Core.Portability;

public enum PortabilityEntityType
{
    Items = 0,
    Locations = 1,
    Categories = 2,
}

public enum ImportRowAction
{
    Create = 0,
    Update = 1,
    Skip = 2,
    Error = 3,
}

public sealed record CategoryAttributeTemplateExportRecord(
    string Name,
    AttributeFieldType FieldType,
    string? Unit,
    IReadOnlyList<string> Options,
    bool IsRequired,
    int SortOrder
);

public sealed record CategoryExportRecord(
    string Name,
    string? Description,
    string? Icon,
    IReadOnlyList<CategoryAttributeTemplateExportRecord> AttributeTemplates
);

public sealed record LocationExportRecord(
    string ShortCode,
    string Name,
    string? ParentShortCode,
    LocationNodeType NodeType,
    string? Description,
    string? Icon,
    string? ContainerStyle,
    string? PrimaryColor,
    string? AccentColor,
    string? ColorLabel,
    bool IsPrivate,
    double? MapPinX = null,
    double? MapPinY = null
);

public sealed record ItemAttributeExportRecord(
    string AttributeName,
    AttributeFieldType FieldType,
    string? Unit,
    string Value
);

public sealed record ItemExportRecord(
    string ShortCode,
    string Name,
    ItemType ItemType,
    ItemStatus Status,
    ItemCondition Condition,
    string? HomeLocationShortCode,
    string? CategoryName,
    string? ParentItemShortCode,
    string? Description,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<string> Tags,
    string? Brand,
    string? ModelNumber,
    string? SerialNumber,
    string? BarcodeNumber,
    decimal CurrentQuantity,
    string? Unit,
    decimal? MinQuantity,
    DateTimeOffset? PurchaseDate,
    string? Retailer,
    decimal? PurchasePrice,
    decimal? EstimatedReplacementValue,
    DateTimeOffset? ReturnWindowEndDate,
    DateTimeOffset? WarrantyExpirationDate,
    string? WarrantyNotes,
    bool IsPrivate,
    IReadOnlyList<ItemAttributeExportRecord> AttributeValues,
    decimal? StagingTargetPrice = null,
    string? StagingListingNotes = null,
    DateTimeOffset? StagedAt = null,
    DispositionReason? DispositionReason = null,
    string? DispositionNote = null,
    decimal? SalePrice = null,
    DateTimeOffset? ArchivedAt = null,
    DateTimeOffset? ReturnWindowAlertDismissedAt = null,
    DateTimeOffset? WarrantyAlertDismissedAt = null,
    IReadOnlyList<Guid>? SharedWithUserIds = null
);

public sealed record QrCodeExportRecord(
    string Token,
    QrTargetType TargetType,
    string? LocationShortCode,
    string? ItemShortCode,
    string? LabelNote,
    int PrintedCount
);

public sealed record LoadoutItemExportRecord(
    string ItemShortCode,
    decimal RequiredQuantity,
    bool IsConsumable,
    int SortOrder
);

public sealed record LoadoutExportRecord(
    string Name,
    string? Description,
    string? Icon,
    bool IsPrivate,
    IReadOnlyList<LoadoutItemExportRecord> Items
);

public sealed record MaintenanceScheduleExportRecord(
    string ItemShortCode,
    string Title,
    string? Description,
    int IntervalValue,
    MaintenanceIntervalUnit IntervalUnit,
    DateTimeOffset? LastCompletedAt,
    DateTimeOffset NextDueAt,
    bool IsActive
);

public sealed record ItemAttachmentExportRecord(
    string ItemShortCode,
    AttachmentType AttachmentType,
    string FileName,
    string ContentType,
    string? Notes,
    bool IsPrimaryPhoto,
    string? ExtractedText,
    string ArchiveEntryPath
);

public sealed record LocationCoverPhotoExportRecord(
    string LocationShortCode,
    string FileName,
    string ContentType,
    string ArchiveEntryPath
);

public sealed record WhereHouseExportBundleDto(
    string FormatVersion,
    DateTimeOffset ExportedAt,
    IReadOnlyList<CategoryExportRecord> Categories,
    IReadOnlyList<LocationExportRecord> Locations,
    IReadOnlyList<ItemExportRecord> Items,
    IReadOnlyList<QrCodeExportRecord>? QrCodes = null,
    IReadOnlyList<LoadoutExportRecord>? Loadouts = null,
    IReadOnlyList<MaintenanceScheduleExportRecord>? MaintenanceSchedules = null,
    IReadOnlyList<ItemAttachmentExportRecord>? Attachments = null,
    IReadOnlyList<LocationCoverPhotoExportRecord>? LocationCoverPhotos = null
);

public sealed record FullBackupArchiveResult(
    byte[] ZipBytes,
    string FileName,
    int CategoriesCount,
    int LocationsCount,
    int ItemsCount,
    int AttachmentsCount,
    int QrCodesCount,
    int LoadoutsCount,
    int MaintenanceSchedulesCount
);

public sealed record CsvImportRequest(
    PortabilityEntityType EntityType,
    [Required] string CsvContent,
    bool DryRun = true,
    bool UpdateExisting = true,
    IReadOnlyDictionary<string, string>? ColumnMapping = null
);

public sealed record JsonImportRequest(
    [Required] string JsonContent,
    bool DryRun = true,
    bool UpdateExisting = true
);

public sealed record ImportRowPreviewDto(
    int RowNumber,
    string EntityType,
    string Identifier,
    string Name,
    ImportRowAction Action,
    string Message
);

public sealed record ImportResultDto(
    bool DryRun,
    int TotalRowsProcessed,
    int CreatedCount,
    int UpdatedCount,
    int SkippedCount,
    int ErrorCount,
    IReadOnlyList<ImportRowPreviewDto> Rows
);
