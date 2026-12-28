using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using App.Core.Attachments;
using App.Core.Categories;
using App.Core.Items;
using App.Core.Loadouts;
using App.Core.Locations;
using App.Core.Maintenance;
using App.Core.Portability;
using App.Core.QrCodes;
using App.Core.Storage;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class DataPortabilityService(
    AppDbContext dbContext,
    IFileStorageService fileStorageService,
    IImageProcessingService? imageProcessingService = null
) : IDataPortabilityService
{
    private const long MaxSingleZipEntryBytes = 50L * 1024L * 1024L;
    private const long MaxTotalZipUncompressedBytes = 100L * 1024L * 1024L;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    public async Task<WhereHouseExportBundleDto> ExportJsonBundleAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var (bundle, _) = await BuildExportDataAsync(
            userId,
            includeBinaries: false,
            cancellationToken
        );
        return bundle;
    }

    public async Task<FullBackupArchiveResult> ExportFullBackupZipAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var (bundle, binaryEntries) = await BuildExportDataAsync(
            userId,
            includeBinaries: true,
            cancellationToken
        );

        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var manifestEntry = archive.CreateEntry("manifest.json", CompressionLevel.Optimal);
            await using (var manifestStream = manifestEntry.Open())
            {
                await JsonSerializer.SerializeAsync(
                    manifestStream,
                    bundle,
                    JsonOptions,
                    cancellationToken
                );
            }

            foreach (var (archivePath, storagePath) in binaryEntries)
            {
                await using var sourceStream = await fileStorageService.OpenReadAsync(
                    storagePath,
                    cancellationToken
                );
                if (sourceStream is null)
                {
                    continue;
                }

                var entry = archive.CreateEntry(archivePath, CompressionLevel.Optimal);
                await using var targetStream = entry.Open();
                await sourceStream.CopyToAsync(targetStream, cancellationToken);
            }
        }

        var zipBytes = ms.ToArray();
        var fileName = $"wherehouse-full-backup-{DateTime.UtcNow:yyyyMMdd_HHmmss}.zip";

        return new FullBackupArchiveResult(
            zipBytes,
            fileName,
            bundle.Categories.Count,
            bundle.Locations.Count,
            bundle.Items.Count,
            bundle.Attachments?.Count ?? 0,
            bundle.QrCodes?.Count ?? 0,
            bundle.Loadouts?.Count ?? 0,
            bundle.MaintenanceSchedules?.Count ?? 0
        );
    }

    public async Task<string> ExportCsvAsync(
        Guid userId,
        PortabilityEntityType entityType,
        CancellationToken cancellationToken = default
    )
    {
        var sb = new StringBuilder();

        if (entityType == PortabilityEntityType.Items)
        {
            var bundle = await ExportJsonBundleAsync(userId, cancellationToken);
            sb.AppendLine(
                "ShortCode,Name,ItemType,Status,Condition,HomeLocationShortCode,CategoryName,ParentItemShortCode,Brand,ModelNumber,SerialNumber,BarcodeNumber,CurrentQuantity,Unit,MinQuantity,PurchasePrice,EstimatedReplacementValue,Retailer,Description,Aliases,Tags,IsPrivate"
            );

            foreach (var item in bundle.Items)
            {
                sb.AppendLine(
                    string.Join(
                        ",",
                        CsvEscape(item.ShortCode),
                        CsvEscape(item.Name),
                        CsvEscape(item.ItemType.ToString()),
                        CsvEscape(item.Status.ToString()),
                        CsvEscape(item.Condition.ToString()),
                        CsvEscape(item.HomeLocationShortCode),
                        CsvEscape(item.CategoryName),
                        CsvEscape(item.ParentItemShortCode),
                        CsvEscape(item.Brand),
                        CsvEscape(item.ModelNumber),
                        CsvEscape(item.SerialNumber),
                        CsvEscape(item.BarcodeNumber),
                        item.CurrentQuantity.ToString(CultureInfo.InvariantCulture),
                        CsvEscape(item.Unit),
                        item.MinQuantity?.ToString(CultureInfo.InvariantCulture) ?? "",
                        item.PurchasePrice?.ToString(CultureInfo.InvariantCulture) ?? "",
                        item.EstimatedReplacementValue?.ToString(CultureInfo.InvariantCulture)
                            ?? "",
                        CsvEscape(item.Retailer),
                        CsvEscape(item.Description),
                        CsvEscape(string.Join("; ", item.Aliases)),
                        CsvEscape(string.Join("; ", item.Tags)),
                        item.IsPrivate ? "true" : "false"
                    )
                );
            }
        }
        else if (entityType == PortabilityEntityType.Locations)
        {
            var bundle = await ExportJsonBundleAsync(userId, cancellationToken);
            sb.AppendLine(
                "ShortCode,Name,ParentShortCode,NodeType,ContainerStyle,PrimaryColor,AccentColor,ColorLabel,Description,Icon,IsPrivate"
            );

            foreach (var loc in bundle.Locations)
            {
                sb.AppendLine(
                    string.Join(
                        ",",
                        CsvEscape(loc.ShortCode),
                        CsvEscape(loc.Name),
                        CsvEscape(loc.ParentShortCode),
                        CsvEscape(loc.NodeType.ToString()),
                        CsvEscape(loc.ContainerStyle),
                        CsvEscape(loc.PrimaryColor),
                        CsvEscape(loc.AccentColor),
                        CsvEscape(loc.ColorLabel),
                        CsvEscape(loc.Description),
                        CsvEscape(loc.Icon),
                        loc.IsPrivate ? "true" : "false"
                    )
                );
            }
        }
        else if (entityType == PortabilityEntityType.Categories)
        {
            var bundle = await ExportJsonBundleAsync(userId, cancellationToken);
            sb.AppendLine("Name,Description,Icon,AttributeTemplates");

            foreach (var cat in bundle.Categories)
            {
                var templateSummary = string.Join(
                    "; ",
                    cat.AttributeTemplates.Select(t =>
                        $"{t.Name} ({t.FieldType}{(string.IsNullOrEmpty(t.Unit) ? "" : " " + t.Unit)})"
                    )
                );

                sb.AppendLine(
                    string.Join(
                        ",",
                        CsvEscape(cat.Name),
                        CsvEscape(cat.Description),
                        CsvEscape(cat.Icon),
                        CsvEscape(templateSummary)
                    )
                );
            }
        }

        return sb.ToString();
    }

    public async Task<ImportResultDto> ImportJsonBundleAsync(
        Guid userId,
        JsonImportRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.JsonContent))
        {
            return SingleErrorResult(request.DryRun, "Bundle", "JSON content is empty.");
        }

        WhereHouseExportBundleDto? bundle;
        try
        {
            bundle = JsonSerializer.Deserialize<WhereHouseExportBundleDto>(
                request.JsonContent,
                JsonOptions
            );
        }
        catch (JsonException ex)
        {
            return SingleErrorResult(request.DryRun, "Bundle", $"Invalid JSON: {ex.Message}");
        }

        if (bundle is null)
        {
            return SingleErrorResult(request.DryRun, "Bundle", "Parsed JSON bundle is null.");
        }

        return await ImportBundleCoreAsync(
            userId,
            bundle,
            request.DryRun,
            request.UpdateExisting,
            zipEntries: null,
            cancellationToken
        );
    }

    public async Task<ImportResultDto> ImportFullBackupZipAsync(
        Guid userId,
        Stream zipStream,
        bool dryRun = true,
        bool updateExisting = true,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(zipStream);

        Dictionary<string, byte[]>? entriesByPath;
        try
        {
            entriesByPath = await ReadValidatedZipEntriesAsync(zipStream, cancellationToken);
        }
        catch (InvalidDataException ex)
        {
            return SingleErrorResult(dryRun, "BackupZip", ex.Message);
        }

        if (
            !entriesByPath.TryGetValue("manifest.json", out var manifestBytes)
            && entriesByPath.Keys.FirstOrDefault(k =>
                k.Equals("manifest.json", StringComparison.OrdinalIgnoreCase)
            )
                is string altManifestKey
        )
        {
            manifestBytes = entriesByPath[altManifestKey];
        }

        if (manifestBytes is null || manifestBytes.Length == 0)
        {
            return SingleErrorResult(
                dryRun,
                "BackupZip",
                "Backup archive is missing a valid 'manifest.json' file."
            );
        }

        WhereHouseExportBundleDto? bundle;
        try
        {
            bundle = JsonSerializer.Deserialize<WhereHouseExportBundleDto>(
                manifestBytes,
                JsonOptions
            );
        }
        catch (JsonException ex)
        {
            return SingleErrorResult(
                dryRun,
                "BackupZip",
                $"Invalid 'manifest.json' inside ZIP archive: {ex.Message}"
            );
        }

        if (bundle is null)
        {
            return SingleErrorResult(dryRun, "BackupZip", "Parsed manifest.json is null.");
        }

        return await ImportBundleCoreAsync(
            userId,
            bundle,
            dryRun,
            updateExisting,
            entriesByPath,
            cancellationToken
        );
    }

    private async Task<(
        WhereHouseExportBundleDto Bundle,
        List<(string ArchiveEntryPath, string StorageRelativePath)> BinaryEntries
    )> BuildExportDataAsync(Guid userId, bool includeBinaries, CancellationToken cancellationToken)
    {
        var allLocations = await dbContext
            .LocationNodes.AsNoTracking()
            .ToListAsync(cancellationToken);
        var locationDict = allLocations.ToDictionary(l => l.Id);

        var accessibleLocations = allLocations
            .Where(l => ItemAccessHelper.IsLocationAccessible(l, userId, locationDict))
            .ToList();
        var accessibleLocationIds = accessibleLocations.Select(l => l.Id).ToHashSet();

        var orderedLocations = OrderLocationsTopologically(accessibleLocations);

        var categories = await dbContext
            .Categories.AsNoTracking()
            .Include(c => c.AttributeTemplates)
            .OrderBy(c => c.Name)
            .ToListAsync(cancellationToken);

        var items = await dbContext
            .InventoryItems.AsNoTracking()
            .Include(i => i.Category)
            .Include(i => i.HomeLocation)
            .Include(i => i.ParentItem)
            .Include(i => i.AttributeValues)
            .Include(i => i.Attachments)
            .OrderBy(i => i.Name)
            .ToListAsync(cancellationToken);

        var accessibleItems = items
            .Where(i => ItemAccessHelper.IsItemAccessible(i, userId, locationDict))
            .ToList();
        var accessibleItemMap = accessibleItems.ToDictionary(i => i.Id);

        var categoryExports = categories
            .Select(c => new CategoryExportRecord(
                c.Name,
                c.Description,
                c.Icon,
                c.AttributeTemplates.OrderBy(t => t.SortOrder)
                    .Select(t => new CategoryAttributeTemplateExportRecord(
                        t.Name,
                        t.FieldType,
                        t.Unit,
                        ParseOptionsJson(t.OptionsJson),
                        t.IsRequired,
                        t.SortOrder
                    ))
                    .ToList()
            ))
            .ToList();

        var locationExports = orderedLocations
            .Select(l =>
            {
                string? parentCode = null;
                if (l.ParentId.HasValue && locationDict.TryGetValue(l.ParentId.Value, out var p))
                {
                    parentCode = p.ShortCode;
                }
                return new LocationExportRecord(
                    l.ShortCode,
                    l.Name,
                    parentCode,
                    l.NodeType,
                    l.Description,
                    l.Icon,
                    l.ContainerStyle,
                    l.PrimaryColor,
                    l.AccentColor,
                    l.ColorLabel,
                    l.IsPrivate,
                    l.MapPinX,
                    l.MapPinY
                );
            })
            .ToList();

        var itemExports = accessibleItems
            .Select(i =>
            {
                var aliases = ParseCommaSeparated(i.Aliases);
                var tags = ParseCommaSeparated(i.Tags);
                var attrExports = i
                    .AttributeValues.Select(v => new ItemAttributeExportRecord(
                        v.AttributeName,
                        v.FieldType,
                        v.Unit,
                        v.Value
                    ))
                    .ToList();

                return new ItemExportRecord(
                    i.ShortCode,
                    i.Name,
                    i.ItemType,
                    i.Status,
                    i.Condition,
                    i.HomeLocation?.ShortCode,
                    i.Category?.Name,
                    i.ParentItem?.ShortCode,
                    i.Description,
                    aliases,
                    tags,
                    i.Brand,
                    i.ModelNumber,
                    i.SerialNumber,
                    i.BarcodeNumber,
                    i.CurrentQuantity,
                    i.Unit,
                    i.MinQuantity,
                    i.PurchaseDate,
                    i.Retailer,
                    i.PurchasePrice,
                    i.EstimatedReplacementValue,
                    i.ReturnWindowEndDate,
                    i.WarrantyExpirationDate,
                    i.WarrantyNotes,
                    i.IsPrivate,
                    attrExports,
                    i.StagingTargetPrice,
                    i.StagingListingNotes,
                    i.StagedAt,
                    i.DispositionReason,
                    i.DispositionNote,
                    i.SalePrice,
                    i.ArchivedAt,
                    i.ReturnWindowAlertDismissedAt,
                    i.WarrantyAlertDismissedAt,
                    SharedWithUserIds: ItemService.DeserializeSharedUserIds(i.SharedWithUserIdsJson)
                );
            })
            .ToList();

        var qrCodes = await dbContext
            .QrCodes.AsNoTracking()
            .OrderBy(q => q.Token)
            .ToListAsync(cancellationToken);

        var qrExports = new List<QrCodeExportRecord>();
        foreach (var q in qrCodes)
        {
            if (q.TargetType == QrTargetType.LocationNode)
            {
                if (
                    !q.LocationNodeId.HasValue
                    || !accessibleLocationIds.Contains(q.LocationNodeId.Value)
                )
                {
                    continue;
                }
                qrExports.Add(
                    new QrCodeExportRecord(
                        q.Token,
                        q.TargetType,
                        locationDict[q.LocationNodeId.Value].ShortCode,
                        null,
                        q.LabelNote,
                        q.PrintedCount
                    )
                );
            }
            else if (q.TargetType == QrTargetType.Item)
            {
                if (
                    !q.ItemId.HasValue
                    || !accessibleItemMap.TryGetValue(q.ItemId.Value, out var itm)
                )
                {
                    continue;
                }
                qrExports.Add(
                    new QrCodeExportRecord(
                        q.Token,
                        q.TargetType,
                        null,
                        itm.ShortCode,
                        q.LabelNote,
                        q.PrintedCount
                    )
                );
            }
            else if (q.CreatedByUserId == userId)
            {
                qrExports.Add(
                    new QrCodeExportRecord(
                        q.Token,
                        QrTargetType.Unassigned,
                        null,
                        null,
                        q.LabelNote,
                        q.PrintedCount
                    )
                );
            }
        }

        var loadouts = await dbContext
            .Loadouts.AsNoTracking()
            .Include(l => l.Items)
            .Where(l => !l.IsPrivate || l.OwnerId == userId)
            .OrderBy(l => l.Name)
            .ToListAsync(cancellationToken);

        var loadoutExports = loadouts
            .Select(l => new LoadoutExportRecord(
                l.Name,
                l.Description,
                l.Icon,
                l.IsPrivate,
                l.Items.OrderBy(li => li.SortOrder)
                    .Where(li => accessibleItemMap.ContainsKey(li.ItemId))
                    .Select(li => new LoadoutItemExportRecord(
                        accessibleItemMap[li.ItemId].ShortCode,
                        li.RequiredQuantity,
                        li.IsConsumable,
                        li.SortOrder
                    ))
                    .ToList()
            ))
            .ToList();

        var schedules = await dbContext
            .MaintenanceSchedules.AsNoTracking()
            .OrderBy(s => s.NextDueAt)
            .ToListAsync(cancellationToken);

        var scheduleExports = schedules
            .Where(s => accessibleItemMap.ContainsKey(s.ItemId))
            .Select(s => new MaintenanceScheduleExportRecord(
                accessibleItemMap[s.ItemId].ShortCode,
                s.Title,
                s.Description,
                s.IntervalValue,
                s.IntervalUnit,
                s.LastCompletedAt,
                s.NextDueAt,
                s.IsActive
            ))
            .ToList();

        var binaryEntries = new List<(string ArchiveEntryPath, string StorageRelativePath)>();
        List<ItemAttachmentExportRecord>? attachmentExports = null;
        List<LocationCoverPhotoExportRecord>? coverExports = null;

        if (includeBinaries)
        {
            attachmentExports = [];
            foreach (var item in accessibleItems)
            {
                foreach (var att in item.Attachments.OrderBy(a => a.CreatedAt))
                {
                    await using var probe = await fileStorageService.OpenReadAsync(
                        att.StorageRelativePath,
                        cancellationToken
                    );
                    if (probe is null)
                    {
                        continue;
                    }

                    var safeItemCode = SanitizeZipSegment(item.ShortCode);
                    var safeFileName = SanitizeZipSegment(att.FileName);
                    var archivePath =
                        $"attachments/{safeItemCode}/{att.Id.ToString("N")[..8]}_{safeFileName}";

                    binaryEntries.Add((archivePath, att.StorageRelativePath));
                    attachmentExports.Add(
                        new ItemAttachmentExportRecord(
                            item.ShortCode,
                            att.AttachmentType,
                            att.FileName,
                            att.ContentType,
                            att.Notes,
                            att.IsPrimaryPhoto,
                            att.ExtractedText,
                            archivePath
                        )
                    );
                }
            }

            coverExports = [];
            foreach (var loc in orderedLocations)
            {
                if (string.IsNullOrWhiteSpace(loc.CoverPhotoRelativePath))
                {
                    continue;
                }

                await using var probe = await fileStorageService.OpenReadAsync(
                    loc.CoverPhotoRelativePath,
                    cancellationToken
                );
                if (probe is null)
                {
                    continue;
                }

                var fileName = Path.GetFileName(loc.CoverPhotoRelativePath);
                var safeLocCode = SanitizeZipSegment(loc.ShortCode);
                var safeFileName = SanitizeZipSegment(fileName);
                var archivePath = $"location-covers/{safeLocCode}/{safeFileName}";

                binaryEntries.Add((archivePath, loc.CoverPhotoRelativePath));
                coverExports.Add(
                    new LocationCoverPhotoExportRecord(
                        loc.ShortCode,
                        fileName,
                        loc.CoverPhotoContentType ?? "image/jpeg",
                        archivePath
                    )
                );
            }
        }

        var bundle = new WhereHouseExportBundleDto(
            "2.0",
            DateTimeOffset.UtcNow,
            categoryExports,
            locationExports,
            itemExports,
            qrExports,
            loadoutExports,
            scheduleExports,
            attachmentExports,
            coverExports
        );

        return (bundle, binaryEntries);
    }

    private async Task<ImportResultDto> ImportBundleCoreAsync(
        Guid userId,
        WhereHouseExportBundleDto bundle,
        bool dryRun,
        bool updateExisting,
        Dictionary<string, byte[]>? zipEntries,
        CancellationToken cancellationToken
    )
    {
        var recordCount =
            (bundle.Categories?.Count ?? 0)
            + (bundle.Locations?.Count ?? 0)
            + (bundle.Items?.Count ?? 0)
            + (bundle.QrCodes?.Count ?? 0)
            + (bundle.Loadouts?.Count ?? 0)
            + (bundle.MaintenanceSchedules?.Count ?? 0)
            + (bundle.Attachments?.Count ?? 0)
            + (bundle.LocationCoverPhotos?.Count ?? 0);

        if (recordCount > 25_000)
        {
            return SingleErrorResult(
                dryRun,
                "Bundle",
                "Import bundle exceeds maximum of 25,000 records."
            );
        }

        var previews = new List<ImportRowPreviewDto>();
        var totalRows = 0;
        var createdCount = 0;
        var updatedCount = 0;
        var skippedCount = 0;
        var errorCount = 0;
        var rowNum = 1;

        // Step 1: Categories
        var existingCategories = await dbContext
            .Categories.Include(c => c.AttributeTemplates)
            .ToListAsync(cancellationToken);
        var categoryMap = existingCategories.ToDictionary(
            c => c.Name.Trim(),
            c => c,
            StringComparer.OrdinalIgnoreCase
        );

        foreach (var cat in bundle.Categories ?? [])
        {
            totalRows++;
            if (string.IsNullOrWhiteSpace(cat.Name))
            {
                errorCount++;
                previews.Add(
                    new ImportRowPreviewDto(
                        rowNum++,
                        "Category",
                        "",
                        "",
                        ImportRowAction.Error,
                        "Category name is required."
                    )
                );
                continue;
            }

            if (categoryMap.TryGetValue(cat.Name.Trim(), out var existingCat))
            {
                if (updateExisting)
                {
                    updatedCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "Category",
                            existingCat.Id.ToString(),
                            cat.Name,
                            ImportRowAction.Update,
                            "Category already exists; attributes updated."
                        )
                    );

                    if (!dryRun)
                    {
                        if (!string.IsNullOrWhiteSpace(cat.Description))
                        {
                            existingCat.Description = cat.Description.Trim();
                        }
                        if (!string.IsNullOrWhiteSpace(cat.Icon))
                        {
                            existingCat.Icon = cat.Icon.Trim();
                        }
                    }
                }
                else
                {
                    skippedCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "Category",
                            existingCat.Id.ToString(),
                            cat.Name,
                            ImportRowAction.Skip,
                            "Category already exists (skipped)."
                        )
                    );
                }
            }
            else
            {
                createdCount++;
                previews.Add(
                    new ImportRowPreviewDto(
                        rowNum++,
                        "Category",
                        cat.Name,
                        cat.Name,
                        ImportRowAction.Create,
                        "Category will be created."
                    )
                );

                if (!dryRun)
                {
                    var newCat = new Category
                    {
                        Id = Guid.NewGuid(),
                        Name = cat.Name.Trim(),
                        Description = cat.Description?.Trim(),
                        Icon = cat.Icon?.Trim(),
                    };

                    if (cat.AttributeTemplates is { Count: > 0 })
                    {
                        foreach (var tmpl in cat.AttributeTemplates)
                        {
                            newCat.AttributeTemplates.Add(
                                new CategoryAttributeTemplate
                                {
                                    Id = Guid.NewGuid(),
                                    CategoryId = newCat.Id,
                                    Name = tmpl.Name.Trim(),
                                    FieldType = tmpl.FieldType,
                                    Unit = tmpl.Unit?.Trim(),
                                    OptionsJson = tmpl.Options is { Count: > 0 }
                                        ? JsonSerializer.Serialize(
                                            tmpl.Options.Select(o => o.Trim()).ToList()
                                        )
                                        : null,
                                    IsRequired = tmpl.IsRequired,
                                    SortOrder = tmpl.SortOrder,
                                }
                            );
                        }
                    }

                    dbContext.Categories.Add(newCat);
                    categoryMap[newCat.Name] = newCat;
                }
            }
        }

        if (!dryRun)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        // Step 2: Locations
        var allLocations = await dbContext.LocationNodes.ToListAsync(cancellationToken);
        var locationDict = allLocations.ToDictionary(l => l.Id);
        var locationCodeMap = allLocations.ToDictionary(
            l => l.ShortCode.Trim(),
            l => l,
            StringComparer.OrdinalIgnoreCase
        );

        foreach (var loc in bundle.Locations ?? [])
        {
            totalRows++;
            if (string.IsNullOrWhiteSpace(loc.Name))
            {
                errorCount++;
                previews.Add(
                    new ImportRowPreviewDto(
                        rowNum++,
                        "Location",
                        loc.ShortCode,
                        "",
                        ImportRowAction.Error,
                        "Location name is required."
                    )
                );
                continue;
            }

            var code = string.IsNullOrWhiteSpace(loc.ShortCode)
                ? null
                : loc.ShortCode.Trim().ToUpperInvariant();

            LocationNode? existingLoc = null;
            if (code is not null && locationCodeMap.TryGetValue(code, out existingLoc))
            {
                if (!ItemAccessHelper.IsLocationAccessible(existingLoc, userId, locationDict))
                {
                    errorCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "Location",
                            code,
                            loc.Name,
                            ImportRowAction.Error,
                            "Cannot overwrite a restricted private location belonging to another user."
                        )
                    );
                    continue;
                }

                if (updateExisting)
                {
                    if (
                        existingLoc.OwnerId != Guid.Empty
                        && existingLoc.OwnerId != userId
                        && existingLoc.IsPrivate != loc.IsPrivate
                    )
                    {
                        errorCount++;
                        previews.Add(
                            new ImportRowPreviewDto(
                                rowNum++,
                                "Location",
                                code,
                                loc.Name,
                                ImportRowAction.Error,
                                "Only the location owner can change its privacy setting."
                            )
                        );
                        continue;
                    }

                    updatedCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "Location",
                            code,
                            loc.Name,
                            ImportRowAction.Update,
                            "Location exists and will be updated."
                        )
                    );

                    if (!dryRun)
                    {
                        existingLoc.Name = loc.Name.Trim();
                        existingLoc.Description = loc.Description?.Trim();
                        existingLoc.NodeType = loc.NodeType;
                        existingLoc.ContainerStyle = loc.ContainerStyle?.Trim();
                        existingLoc.PrimaryColor = loc.PrimaryColor?.Trim();
                        existingLoc.AccentColor = loc.AccentColor?.Trim();
                        existingLoc.ColorLabel = loc.ColorLabel?.Trim();
                        existingLoc.Icon = loc.Icon?.Trim();
                        existingLoc.IsPrivate = loc.IsPrivate;
                        existingLoc.MapPinX = loc.MapPinX;
                        existingLoc.MapPinY = loc.MapPinY;
                    }
                }
                else
                {
                    skippedCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "Location",
                            code,
                            loc.Name,
                            ImportRowAction.Skip,
                            "Location exists (skipped)."
                        )
                    );
                }
            }
            else
            {
                createdCount++;
                previews.Add(
                    new ImportRowPreviewDto(
                        rowNum++,
                        "Location",
                        code ?? "Auto",
                        loc.Name,
                        ImportRowAction.Create,
                        "Location will be created."
                    )
                );

                if (!dryRun)
                {
                    Guid? parentId = null;
                    if (
                        !string.IsNullOrWhiteSpace(loc.ParentShortCode)
                        && locationCodeMap.TryGetValue(
                            loc.ParentShortCode.Trim().ToUpperInvariant(),
                            out var parentLoc
                        )
                    )
                    {
                        parentId = parentLoc.Id;
                    }

                    var newShortCode = code;
                    if (string.IsNullOrWhiteSpace(newShortCode))
                    {
                        newShortCode = LocationShortCodeGenerator.GenerateNextShortCode(
                            loc.NodeType,
                            locationCodeMap.Keys
                        );
                    }

                    var newLoc = new LocationNode
                    {
                        Id = Guid.NewGuid(),
                        Name = loc.Name.Trim(),
                        ShortCode = newShortCode,
                        NodeType = loc.NodeType,
                        ParentId = parentId,
                        Description = loc.Description?.Trim(),
                        ContainerStyle = loc.ContainerStyle?.Trim(),
                        PrimaryColor = loc.PrimaryColor?.Trim(),
                        AccentColor = loc.AccentColor?.Trim(),
                        ColorLabel = loc.ColorLabel?.Trim(),
                        Icon = loc.Icon?.Trim(),
                        IsPrivate = loc.IsPrivate,
                        MapPinX = loc.MapPinX,
                        MapPinY = loc.MapPinY,
                        OwnerId = userId,
                    };

                    dbContext.LocationNodes.Add(newLoc);
                    locationCodeMap[newLoc.ShortCode] = newLoc;
                    locationDict[newLoc.Id] = newLoc;
                }
            }
        }

        if (!dryRun)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        // Step 3: Items
        var allItems = await dbContext
            .InventoryItems.Include(i => i.AttributeValues)
            .ToListAsync(cancellationToken);
        var itemCodeMap = allItems.ToDictionary(
            i => i.ShortCode.Trim(),
            i => i,
            StringComparer.OrdinalIgnoreCase
        );
        var pendingParentLinks = new List<(InventoryItem Item, string ParentShortCode)>();

        foreach (var item in bundle.Items ?? [])
        {
            totalRows++;
            if (string.IsNullOrWhiteSpace(item.Name))
            {
                errorCount++;
                previews.Add(
                    new ImportRowPreviewDto(
                        rowNum++,
                        "Item",
                        item.ShortCode,
                        "",
                        ImportRowAction.Error,
                        "Item name is required."
                    )
                );
                continue;
            }

            var itemCode = string.IsNullOrWhiteSpace(item.ShortCode)
                ? null
                : item.ShortCode.Trim().ToUpperInvariant();

            InventoryItem? existingItem = null;
            if (itemCode is not null && itemCodeMap.TryGetValue(itemCode, out existingItem))
            {
                if (!ItemAccessHelper.IsItemAccessible(existingItem, userId, locationDict))
                {
                    errorCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "Item",
                            itemCode,
                            item.Name,
                            ImportRowAction.Error,
                            "Cannot overwrite a restricted private item belonging to another user."
                        )
                    );
                    continue;
                }

                if (updateExisting)
                {
                    if (
                        existingItem.OwnerId != Guid.Empty
                        && existingItem.OwnerId != userId
                        && existingItem.IsPrivate != item.IsPrivate
                    )
                    {
                        errorCount++;
                        previews.Add(
                            new ImportRowPreviewDto(
                                rowNum++,
                                "Item",
                                itemCode,
                                item.Name,
                                ImportRowAction.Error,
                                "Only the item owner can change its privacy setting."
                            )
                        );
                        continue;
                    }

                    updatedCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "Item",
                            itemCode,
                            item.Name,
                            ImportRowAction.Update,
                            "Item exists and will be updated."
                        )
                    );

                    if (!dryRun)
                    {
                        ApplyItemFields(existingItem, item, locationCodeMap, categoryMap);
                        if (!string.IsNullOrWhiteSpace(item.ParentItemShortCode))
                        {
                            pendingParentLinks.Add((existingItem, item.ParentItemShortCode));
                        }
                    }
                }
                else
                {
                    skippedCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "Item",
                            itemCode,
                            item.Name,
                            ImportRowAction.Skip,
                            "Item exists (skipped)."
                        )
                    );
                }
            }
            else
            {
                createdCount++;
                previews.Add(
                    new ImportRowPreviewDto(
                        rowNum++,
                        "Item",
                        itemCode ?? "Auto",
                        item.Name,
                        ImportRowAction.Create,
                        "Item will be created."
                    )
                );

                if (!dryRun)
                {
                    var newShortCode = string.IsNullOrWhiteSpace(itemCode)
                        ? ItemShortCodeGenerator.GenerateNextShortCode(itemCodeMap.Keys)
                        : itemCode;

                    var newItem = new InventoryItem
                    {
                        Id = Guid.NewGuid(),
                        ShortCode = newShortCode,
                        OwnerId = userId,
                        LastTouchedAt = DateTimeOffset.UtcNow,
                    };

                    ApplyItemFields(newItem, item, locationCodeMap, categoryMap);

                    if (item.AttributeValues is { Count: > 0 })
                    {
                        foreach (var attr in item.AttributeValues)
                        {
                            newItem.AttributeValues.Add(
                                new ItemAttributeValue
                                {
                                    Id = Guid.NewGuid(),
                                    ItemId = newItem.Id,
                                    AttributeName = attr.AttributeName.Trim(),
                                    FieldType = attr.FieldType,
                                    Unit = attr.Unit?.Trim(),
                                    Value = attr.Value.Trim(),
                                }
                            );
                        }
                    }

                    dbContext.InventoryItems.Add(newItem);
                    itemCodeMap[newItem.ShortCode] = newItem;

                    if (!string.IsNullOrWhiteSpace(item.ParentItemShortCode))
                    {
                        pendingParentLinks.Add((newItem, item.ParentItemShortCode));
                    }
                }
            }
        }

        if (!dryRun)
        {
            foreach (var (child, parentCode) in pendingParentLinks)
            {
                if (
                    itemCodeMap.TryGetValue(parentCode.Trim().ToUpperInvariant(), out var parent)
                    && parent.Id != child.Id
                )
                {
                    child.ParentItemId = parent.Id;
                }
            }

            await dbContext.SaveChangesAsync(cancellationToken);
        }

        // Step 4: QR Code bindings (v2.0)
        if (bundle.QrCodes is { Count: > 0 })
        {
            var existingQrs = await dbContext.QrCodes.ToDictionaryAsync(
                q => q.Token,
                StringComparer.OrdinalIgnoreCase,
                cancellationToken
            );

            foreach (var qrRec in bundle.QrCodes)
            {
                totalRows++;
                if (string.IsNullOrWhiteSpace(qrRec.Token))
                {
                    errorCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "QrCode",
                            "",
                            "",
                            ImportRowAction.Error,
                            "QR token cannot be empty."
                        )
                    );
                    continue;
                }

                var token = qrRec.Token.Trim().ToUpperInvariant();
                if (existingQrs.TryGetValue(token, out var existingQr))
                {
                    if (!updateExisting)
                    {
                        skippedCount++;
                        previews.Add(
                            new ImportRowPreviewDto(
                                rowNum++,
                                "QrCode",
                                token,
                                qrRec.LabelNote ?? token,
                                ImportRowAction.Skip,
                                "QR code already exists (skipped)."
                            )
                        );
                        continue;
                    }

                    updatedCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "QrCode",
                            token,
                            qrRec.LabelNote ?? token,
                            ImportRowAction.Update,
                            "QR code binding will be updated."
                        )
                    );

                    if (!dryRun)
                    {
                        ApplyQrBinding(existingQr, qrRec, locationCodeMap, itemCodeMap, userId);
                    }
                }
                else
                {
                    createdCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "QrCode",
                            token,
                            qrRec.LabelNote ?? token,
                            ImportRowAction.Create,
                            "QR code will be created."
                        )
                    );

                    if (!dryRun)
                    {
                        var newQr = new QrCode { Token = token, CreatedByUserId = userId };
                        ApplyQrBinding(newQr, qrRec, locationCodeMap, itemCodeMap, userId);
                        dbContext.QrCodes.Add(newQr);
                        existingQrs[token] = newQr;
                    }
                }
            }

            if (!dryRun)
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        // Step 5: Loadouts (v2.0)
        if (bundle.Loadouts is { Count: > 0 })
        {
            var existingLoadouts = await dbContext
                .Loadouts.Include(l => l.Items)
                .Where(l => !l.IsPrivate || l.OwnerId == userId)
                .ToListAsync(cancellationToken);
            var loadoutByName = existingLoadouts
                .GroupBy(l => l.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            foreach (var lRec in bundle.Loadouts)
            {
                totalRows++;
                if (string.IsNullOrWhiteSpace(lRec.Name))
                {
                    errorCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "Loadout",
                            "",
                            "",
                            ImportRowAction.Error,
                            "Loadout name is required."
                        )
                    );
                    continue;
                }

                if (loadoutByName.TryGetValue(lRec.Name.Trim(), out var existingLoadout))
                {
                    if (!updateExisting)
                    {
                        skippedCount++;
                        previews.Add(
                            new ImportRowPreviewDto(
                                rowNum++,
                                "Loadout",
                                lRec.Name,
                                lRec.Name,
                                ImportRowAction.Skip,
                                "Loadout already exists (skipped)."
                            )
                        );
                        continue;
                    }

                    updatedCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "Loadout",
                            lRec.Name,
                            lRec.Name,
                            ImportRowAction.Update,
                            "Loadout template will be updated."
                        )
                    );

                    if (!dryRun)
                    {
                        existingLoadout.Description = lRec.Description?.Trim();
                        existingLoadout.Icon = string.IsNullOrWhiteSpace(lRec.Icon)
                            ? "backpack"
                            : lRec.Icon.Trim();
                        existingLoadout.IsPrivate = lRec.IsPrivate;
                        dbContext.LoadoutItems.RemoveRange(existingLoadout.Items);
                        foreach (var li in lRec.Items ?? [])
                        {
                            if (
                                itemCodeMap.TryGetValue(
                                    li.ItemShortCode.Trim().ToUpperInvariant(),
                                    out var targetItem
                                )
                            )
                            {
                                existingLoadout.Items.Add(
                                    new LoadoutItem
                                    {
                                        LoadoutId = existingLoadout.Id,
                                        ItemId = targetItem.Id,
                                        RequiredQuantity = li.RequiredQuantity,
                                        IsConsumable = li.IsConsumable,
                                        SortOrder = li.SortOrder,
                                    }
                                );
                            }
                        }
                    }
                }
                else
                {
                    createdCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "Loadout",
                            lRec.Name,
                            lRec.Name,
                            ImportRowAction.Create,
                            "Loadout template will be created."
                        )
                    );

                    if (!dryRun)
                    {
                        var newLoadout = new Loadout
                        {
                            Id = Guid.NewGuid(),
                            Name = lRec.Name.Trim(),
                            Description = lRec.Description?.Trim(),
                            Icon = string.IsNullOrWhiteSpace(lRec.Icon)
                                ? "backpack"
                                : lRec.Icon.Trim(),
                            IsPrivate = lRec.IsPrivate,
                            OwnerId = userId,
                            Status = LoadoutStatus.Ready,
                        };
                        foreach (var li in lRec.Items ?? [])
                        {
                            if (
                                itemCodeMap.TryGetValue(
                                    li.ItemShortCode.Trim().ToUpperInvariant(),
                                    out var targetItem
                                )
                            )
                            {
                                newLoadout.Items.Add(
                                    new LoadoutItem
                                    {
                                        LoadoutId = newLoadout.Id,
                                        ItemId = targetItem.Id,
                                        RequiredQuantity = li.RequiredQuantity,
                                        IsConsumable = li.IsConsumable,
                                        SortOrder = li.SortOrder,
                                    }
                                );
                            }
                        }
                        dbContext.Loadouts.Add(newLoadout);
                        loadoutByName[newLoadout.Name] = newLoadout;
                    }
                }
            }

            if (!dryRun)
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        // Step 6: Maintenance Schedules (v2.0)
        if (bundle.MaintenanceSchedules is { Count: > 0 })
        {
            var existingSchedules = await dbContext.MaintenanceSchedules.ToListAsync(
                cancellationToken
            );

            foreach (var sRec in bundle.MaintenanceSchedules)
            {
                totalRows++;
                if (
                    string.IsNullOrWhiteSpace(sRec.Title)
                    || string.IsNullOrWhiteSpace(sRec.ItemShortCode)
                )
                {
                    errorCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "Maintenance",
                            sRec.ItemShortCode ?? "",
                            sRec.Title ?? "",
                            ImportRowAction.Error,
                            "Maintenance schedule requires both an item code and a title."
                        )
                    );
                    continue;
                }

                var targetItemCode = sRec.ItemShortCode.Trim().ToUpperInvariant();
                if (!itemCodeMap.TryGetValue(targetItemCode, out var targetItem))
                {
                    if (
                        dryRun
                        && (
                            bundle.Items?.Any(i =>
                                i.ShortCode.Equals(
                                    targetItemCode,
                                    StringComparison.OrdinalIgnoreCase
                                )
                            )
                            ?? false
                        )
                    )
                    {
                        createdCount++;
                        previews.Add(
                            new ImportRowPreviewDto(
                                rowNum++,
                                "Maintenance",
                                targetItemCode,
                                sRec.Title,
                                ImportRowAction.Create,
                                "Maintenance schedule will be created."
                            )
                        );
                        continue;
                    }

                    skippedCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "Maintenance",
                            targetItemCode,
                            sRec.Title,
                            ImportRowAction.Skip,
                            "Target item for maintenance schedule was not found (skipped)."
                        )
                    );
                    continue;
                }

                var existing = existingSchedules.FirstOrDefault(s =>
                    s.ItemId == targetItem.Id
                    && s.Title.Equals(sRec.Title.Trim(), StringComparison.OrdinalIgnoreCase)
                );

                if (existing is not null)
                {
                    if (!updateExisting)
                    {
                        skippedCount++;
                        previews.Add(
                            new ImportRowPreviewDto(
                                rowNum++,
                                "Maintenance",
                                targetItemCode,
                                sRec.Title,
                                ImportRowAction.Skip,
                                "Maintenance schedule already exists (skipped)."
                            )
                        );
                        continue;
                    }

                    updatedCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "Maintenance",
                            targetItemCode,
                            sRec.Title,
                            ImportRowAction.Update,
                            "Maintenance schedule will be updated."
                        )
                    );

                    if (!dryRun)
                    {
                        existing.Description = sRec.Description?.Trim();
                        existing.IntervalValue = Math.Max(1, sRec.IntervalValue);
                        existing.IntervalUnit = sRec.IntervalUnit;
                        existing.LastCompletedAt = sRec.LastCompletedAt;
                        existing.NextDueAt = sRec.NextDueAt;
                        existing.IsActive = sRec.IsActive;
                    }
                }
                else
                {
                    createdCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "Maintenance",
                            targetItemCode,
                            sRec.Title,
                            ImportRowAction.Create,
                            "Maintenance schedule will be created."
                        )
                    );

                    if (!dryRun)
                    {
                        var sched = new MaintenanceSchedule
                        {
                            Id = Guid.NewGuid(),
                            ItemId = targetItem.Id,
                            Title = sRec.Title.Trim(),
                            Description = sRec.Description?.Trim(),
                            IntervalValue = Math.Max(1, sRec.IntervalValue),
                            IntervalUnit = sRec.IntervalUnit,
                            LastCompletedAt = sRec.LastCompletedAt,
                            NextDueAt = sRec.NextDueAt,
                            IsActive = sRec.IsActive,
                            CreatedByUserId = userId,
                        };
                        dbContext.MaintenanceSchedules.Add(sched);
                        existingSchedules.Add(sched);
                    }
                }
            }

            if (!dryRun)
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        // Step 7: Binary Attachments & Location Cover Photos (ZIP backup restore)
        if (zipEntries is not null)
        {
            if (bundle.LocationCoverPhotos is { Count: > 0 })
            {
                foreach (var cover in bundle.LocationCoverPhotos)
                {
                    totalRows++;
                    var entryPath = NormalizeArchivePath(cover.ArchiveEntryPath);
                    if (
                        entryPath is null
                        || !zipEntries.TryGetValue(entryPath, out var bytes)
                        || bytes.Length == 0
                    )
                    {
                        errorCount++;
                        previews.Add(
                            new ImportRowPreviewDto(
                                rowNum++,
                                "CoverPhoto",
                                cover.LocationShortCode,
                                cover.FileName,
                                ImportRowAction.Error,
                                $"Cover photo entry '{cover.ArchiveEntryPath}' missing from ZIP archive."
                            )
                        );
                        continue;
                    }

                    var locCode = cover.LocationShortCode.Trim().ToUpperInvariant();
                    if (!locationCodeMap.TryGetValue(locCode, out var loc))
                    {
                        if (
                            dryRun
                            && (
                                bundle.Locations?.Any(l =>
                                    l.ShortCode.Equals(locCode, StringComparison.OrdinalIgnoreCase)
                                )
                                ?? false
                            )
                        )
                        {
                            createdCount++;
                            previews.Add(
                                new ImportRowPreviewDto(
                                    rowNum++,
                                    "CoverPhoto",
                                    locCode,
                                    cover.FileName,
                                    ImportRowAction.Create,
                                    "Location cover photo will be restored."
                                )
                            );
                            continue;
                        }

                        skippedCount++;
                        previews.Add(
                            new ImportRowPreviewDto(
                                rowNum++,
                                "CoverPhoto",
                                locCode,
                                cover.FileName,
                                ImportRowAction.Skip,
                                "Target location not found (skipped)."
                            )
                        );
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(loc.CoverPhotoRelativePath) && !updateExisting)
                    {
                        skippedCount++;
                        previews.Add(
                            new ImportRowPreviewDto(
                                rowNum++,
                                "CoverPhoto",
                                locCode,
                                cover.FileName,
                                ImportRowAction.Skip,
                                "Location already has a cover photo (skipped)."
                            )
                        );
                        continue;
                    }

                    createdCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "CoverPhoto",
                            locCode,
                            cover.FileName,
                            ImportRowAction.Create,
                            "Location cover photo will be restored."
                        )
                    );

                    if (!dryRun)
                    {
                        await using var ms = new MemoryStream(bytes);
                        var stored = await fileStorageService.SaveFileAsync(
                            ms,
                            cover.FileName,
                            cancellationToken
                        );
                        string? thumbRelativePath = null;
                        if (imageProcessingService is not null)
                        {
                            var thumb = await imageProcessingService.TryGenerateThumbnailAsync(
                                bytes,
                                cover.ContentType,
                                cancellationToken: cancellationToken
                            );
                            if (thumb is not null)
                            {
                                await using var thumbMs = new MemoryStream(thumb.Bytes);
                                var thumbBase = Path.GetFileNameWithoutExtension(cover.FileName);
                                var storedThumb = await fileStorageService.SaveFileAsync(
                                    thumbMs,
                                    $"{thumbBase}_cover_thumb{thumb.FileExtension}",
                                    cancellationToken
                                );
                                thumbRelativePath = storedThumb.StorageRelativePath;
                            }
                        }

                        loc.CoverAttachmentId = Guid.NewGuid();
                        loc.CoverPhotoRelativePath = stored.StorageRelativePath;
                        loc.CoverThumbnailRelativePath = thumbRelativePath;
                        loc.CoverPhotoContentType = cover.ContentType;
                    }
                }
            }

            if (bundle.Attachments is { Count: > 0 })
            {
                var existingAttachments = await dbContext.ItemAttachments.ToListAsync(
                    cancellationToken
                );

                foreach (var att in bundle.Attachments)
                {
                    totalRows++;
                    var entryPath = NormalizeArchivePath(att.ArchiveEntryPath);
                    if (
                        entryPath is null
                        || !zipEntries.TryGetValue(entryPath, out var bytes)
                        || bytes.Length == 0
                    )
                    {
                        errorCount++;
                        previews.Add(
                            new ImportRowPreviewDto(
                                rowNum++,
                                "Attachment",
                                att.ItemShortCode,
                                att.FileName,
                                ImportRowAction.Error,
                                $"Attachment entry '{att.ArchiveEntryPath}' missing from ZIP archive."
                            )
                        );
                        continue;
                    }

                    var itmCode = att.ItemShortCode.Trim().ToUpperInvariant();
                    if (!itemCodeMap.TryGetValue(itmCode, out var item))
                    {
                        if (
                            dryRun
                            && (
                                bundle.Items?.Any(i =>
                                    i.ShortCode.Equals(itmCode, StringComparison.OrdinalIgnoreCase)
                                )
                                ?? false
                            )
                        )
                        {
                            createdCount++;
                            previews.Add(
                                new ImportRowPreviewDto(
                                    rowNum++,
                                    "Attachment",
                                    itmCode,
                                    att.FileName,
                                    ImportRowAction.Create,
                                    "Attachment will be restored."
                                )
                            );
                            continue;
                        }

                        skippedCount++;
                        previews.Add(
                            new ImportRowPreviewDto(
                                rowNum++,
                                "Attachment",
                                itmCode,
                                att.FileName,
                                ImportRowAction.Skip,
                                "Target item not found (skipped)."
                            )
                        );
                        continue;
                    }

                    var alreadyExists = existingAttachments.Any(a =>
                        a.ItemId == item.Id
                        && a.AttachmentType == att.AttachmentType
                        && a.FileName.Equals(att.FileName, StringComparison.OrdinalIgnoreCase)
                        && a.FileSizeBytes == bytes.Length
                    );

                    if (alreadyExists)
                    {
                        skippedCount++;
                        previews.Add(
                            new ImportRowPreviewDto(
                                rowNum++,
                                "Attachment",
                                itmCode,
                                att.FileName,
                                ImportRowAction.Skip,
                                "Identical attachment already exists on item (skipped)."
                            )
                        );
                        continue;
                    }

                    createdCount++;
                    previews.Add(
                        new ImportRowPreviewDto(
                            rowNum++,
                            "Attachment",
                            itmCode,
                            att.FileName,
                            ImportRowAction.Create,
                            "Attachment will be restored."
                        )
                    );

                    if (!dryRun)
                    {
                        await using var ms = new MemoryStream(bytes);
                        var stored = await fileStorageService.SaveFileAsync(
                            ms,
                            att.FileName,
                            cancellationToken
                        );

                        var extractedText = string.IsNullOrWhiteSpace(att.ExtractedText)
                            ? PdfTextExtractor.ExtractText(bytes, att.ContentType, att.FileName)
                            : att.ExtractedText;

                        string? thumbRelativePath = null;
                        string? thumbContentType = null;
                        if (
                            imageProcessingService is not null
                            && att.AttachmentType == AttachmentType.Photo
                        )
                        {
                            var thumb = await imageProcessingService.TryGenerateThumbnailAsync(
                                bytes,
                                att.ContentType,
                                cancellationToken: cancellationToken
                            );
                            if (thumb is not null)
                            {
                                await using var thumbMs = new MemoryStream(thumb.Bytes);
                                var thumbBase = Path.GetFileNameWithoutExtension(att.FileName);
                                var storedThumb = await fileStorageService.SaveFileAsync(
                                    thumbMs,
                                    $"{thumbBase}_thumb{thumb.FileExtension}",
                                    cancellationToken
                                );
                                thumbRelativePath = storedThumb.StorageRelativePath;
                                thumbContentType = thumb.ContentType;
                            }
                        }

                        var newAtt = new ItemAttachment
                        {
                            Id = Guid.NewGuid(),
                            ItemId = item.Id,
                            AttachmentType = att.AttachmentType,
                            FileName = stored.SanitizedFileName,
                            ContentType = att.ContentType,
                            FileSizeBytes = stored.FileSizeBytes,
                            StorageRelativePath = stored.StorageRelativePath,
                            ThumbnailRelativePath = thumbRelativePath,
                            ThumbnailContentType = thumbContentType,
                            Notes = att.Notes?.Trim(),
                            ExtractedText = extractedText,
                            IsPrimaryPhoto = att.IsPrimaryPhoto,
                            UploadedByUserId = userId,
                        };
                        dbContext.ItemAttachments.Add(newAtt);
                        existingAttachments.Add(newAtt);
                    }
                }
            }

            if (!dryRun)
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        return new ImportResultDto(
            dryRun,
            totalRows,
            createdCount,
            updatedCount,
            skippedCount,
            errorCount,
            previews
        );
    }

    public async Task<ImportResultDto> ImportCsvAsync(
        Guid userId,
        CsvImportRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.CsvContent))
        {
            return SingleErrorResult(request.DryRun, "CSV", "CSV content is empty.");
        }

        var rows = ParseCsvLines(request.CsvContent);
        if (rows.Count < 2)
        {
            return SingleErrorResult(request.DryRun, "CSV", "CSV has no data rows.");
        }

        var header = rows[0];
        var dataRows = rows.Skip(1).ToList();

        if (dataRows.Count > 10_000)
        {
            return new ImportResultDto(
                request.DryRun,
                dataRows.Count,
                0,
                0,
                0,
                1,
                [
                    new ImportRowPreviewDto(
                        1,
                        "CSV",
                        "",
                        "",
                        ImportRowAction.Error,
                        "CSV import exceeds maximum of 10,000 data rows."
                    ),
                ]
            );
        }

        var headerIndexMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < header.Count; i++)
        {
            var rawH = header[i].Trim();
            var normalizedH = NormalizeHeaderName(rawH);
            headerIndexMap[normalizedH] = i;
            headerIndexMap[rawH] = i;
        }

        var bundle = new WhereHouseExportBundleDto(
            "1.0",
            DateTimeOffset.UtcNow,
            Categories: new List<CategoryExportRecord>(),
            Locations: new List<LocationExportRecord>(),
            Items: new List<ItemExportRecord>()
        );

        if (request.EntityType == PortabilityEntityType.Items)
        {
            var itemsList = new List<ItemExportRecord>();
            for (var r = 0; r < dataRows.Count; r++)
            {
                var row = dataRows[r];
                var name = GetCsvVal(row, "Name", request.ColumnMapping, headerIndexMap);
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var shortCode = GetCsvVal(row, "ShortCode", request.ColumnMapping, headerIndexMap);
                var itemTypeStr = GetCsvVal(row, "ItemType", request.ColumnMapping, headerIndexMap);
                Enum.TryParse<ItemType>(itemTypeStr, true, out var itemType);

                var statusStr = GetCsvVal(row, "Status", request.ColumnMapping, headerIndexMap);
                Enum.TryParse<ItemStatus>(statusStr, true, out var status);

                var condStr = GetCsvVal(row, "Condition", request.ColumnMapping, headerIndexMap);
                Enum.TryParse<ItemCondition>(condStr, true, out var condition);

                var homeLocCode =
                    GetCsvVal(row, "HomeLocationShortCode", request.ColumnMapping, headerIndexMap)
                    ?? GetCsvVal(row, "LocationShortCode", request.ColumnMapping, headerIndexMap)
                    ?? GetCsvVal(row, "Location", request.ColumnMapping, headerIndexMap);

                var categoryName =
                    GetCsvVal(row, "CategoryName", request.ColumnMapping, headerIndexMap)
                    ?? GetCsvVal(row, "Category", request.ColumnMapping, headerIndexMap);

                var parentItemCode = GetCsvVal(
                    row,
                    "ParentItemShortCode",
                    request.ColumnMapping,
                    headerIndexMap
                );
                var brand = GetCsvVal(row, "Brand", request.ColumnMapping, headerIndexMap);
                var modelNumber = GetCsvVal(
                    row,
                    "ModelNumber",
                    request.ColumnMapping,
                    headerIndexMap
                );
                var serialNumber = GetCsvVal(
                    row,
                    "SerialNumber",
                    request.ColumnMapping,
                    headerIndexMap
                );
                var barcodeNumber =
                    GetCsvVal(row, "BarcodeNumber", request.ColumnMapping, headerIndexMap)
                    ?? GetCsvVal(row, "Barcode", request.ColumnMapping, headerIndexMap)
                    ?? GetCsvVal(row, "UPC", request.ColumnMapping, headerIndexMap);

                var qtyStr =
                    GetCsvVal(row, "CurrentQuantity", request.ColumnMapping, headerIndexMap)
                    ?? GetCsvVal(row, "Quantity", request.ColumnMapping, headerIndexMap);
                decimal.TryParse(qtyStr, CultureInfo.InvariantCulture, out var currentQty);
                if (currentQty <= 0)
                {
                    currentQty = 1m;
                }

                var unit = GetCsvVal(row, "Unit", request.ColumnMapping, headerIndexMap);

                var minQtyStr = GetCsvVal(
                    row,
                    "MinQuantity",
                    request.ColumnMapping,
                    headerIndexMap
                );
                decimal? minQty = decimal.TryParse(
                    minQtyStr,
                    CultureInfo.InvariantCulture,
                    out var m
                )
                    ? m
                    : null;

                var priceStr = GetCsvVal(
                    row,
                    "PurchasePrice",
                    request.ColumnMapping,
                    headerIndexMap
                );
                decimal? purchasePrice = decimal.TryParse(
                    priceStr,
                    CultureInfo.InvariantCulture,
                    out var p
                )
                    ? p
                    : null;

                var desc = GetCsvVal(row, "Description", request.ColumnMapping, headerIndexMap);
                var aliasesStr = GetCsvVal(row, "Aliases", request.ColumnMapping, headerIndexMap);
                var tagsStr = GetCsvVal(row, "Tags", request.ColumnMapping, headerIndexMap);
                var isPrivateStr = GetCsvVal(
                    row,
                    "IsPrivate",
                    request.ColumnMapping,
                    headerIndexMap
                );
                var isPrivate = string.Equals(
                    isPrivateStr,
                    "true",
                    StringComparison.OrdinalIgnoreCase
                );

                itemsList.Add(
                    new ItemExportRecord(
                        shortCode ?? "",
                        name,
                        itemType,
                        status,
                        condition,
                        homeLocCode,
                        categoryName,
                        parentItemCode,
                        desc,
                        ParseCommaSeparated(aliasesStr),
                        ParseCommaSeparated(tagsStr),
                        brand,
                        modelNumber,
                        serialNumber,
                        barcodeNumber,
                        currentQty,
                        unit,
                        minQty,
                        null,
                        null,
                        purchasePrice,
                        null,
                        null,
                        null,
                        null,
                        isPrivate,
                        []
                    )
                );
            }
            bundle = bundle with { Items = itemsList };
        }
        else if (request.EntityType == PortabilityEntityType.Locations)
        {
            var locList = new List<LocationExportRecord>();
            for (var r = 0; r < dataRows.Count; r++)
            {
                var row = dataRows[r];
                var name = GetCsvVal(row, "Name", request.ColumnMapping, headerIndexMap);
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var shortCode = GetCsvVal(row, "ShortCode", request.ColumnMapping, headerIndexMap);
                var parentCode =
                    GetCsvVal(row, "ParentShortCode", request.ColumnMapping, headerIndexMap)
                    ?? GetCsvVal(row, "ParentCode", request.ColumnMapping, headerIndexMap);

                var nodeTypeStr = GetCsvVal(row, "NodeType", request.ColumnMapping, headerIndexMap);
                Enum.TryParse<LocationNodeType>(nodeTypeStr, true, out var nodeType);

                var containerStyle = GetCsvVal(
                    row,
                    "ContainerStyle",
                    request.ColumnMapping,
                    headerIndexMap
                );
                var primaryColor = GetCsvVal(
                    row,
                    "PrimaryColor",
                    request.ColumnMapping,
                    headerIndexMap
                );
                var accentColor = GetCsvVal(
                    row,
                    "AccentColor",
                    request.ColumnMapping,
                    headerIndexMap
                );
                var colorLabel = GetCsvVal(
                    row,
                    "ColorLabel",
                    request.ColumnMapping,
                    headerIndexMap
                );
                var desc = GetCsvVal(row, "Description", request.ColumnMapping, headerIndexMap);
                var icon = GetCsvVal(row, "Icon", request.ColumnMapping, headerIndexMap);
                var isPrivateStr = GetCsvVal(
                    row,
                    "IsPrivate",
                    request.ColumnMapping,
                    headerIndexMap
                );
                var isPrivate = string.Equals(
                    isPrivateStr,
                    "true",
                    StringComparison.OrdinalIgnoreCase
                );

                locList.Add(
                    new LocationExportRecord(
                        shortCode ?? "",
                        name,
                        parentCode,
                        nodeType,
                        desc,
                        icon,
                        containerStyle,
                        primaryColor,
                        accentColor,
                        colorLabel,
                        isPrivate
                    )
                );
            }
            bundle = bundle with { Locations = locList };
        }
        else if (request.EntityType == PortabilityEntityType.Categories)
        {
            var catList = new List<CategoryExportRecord>();
            for (var r = 0; r < dataRows.Count; r++)
            {
                var row = dataRows[r];
                var name = GetCsvVal(row, "Name", request.ColumnMapping, headerIndexMap);
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var desc = GetCsvVal(row, "Description", request.ColumnMapping, headerIndexMap);
                var icon = GetCsvVal(row, "Icon", request.ColumnMapping, headerIndexMap);

                catList.Add(new CategoryExportRecord(name, desc, icon, []));
            }
            bundle = bundle with { Categories = catList };
        }

        var jsonReq = new JsonImportRequest(
            JsonSerializer.Serialize(bundle, JsonOptions),
            DryRun: request.DryRun,
            UpdateExisting: request.UpdateExisting
        );

        return await ImportJsonBundleAsync(userId, jsonReq, cancellationToken);
    }

    private static void ApplyItemFields(
        InventoryItem target,
        ItemExportRecord item,
        Dictionary<string, LocationNode> locationCodeMap,
        Dictionary<string, Category> categoryMap
    )
    {
        target.Name = item.Name.Trim();
        target.ItemType = item.ItemType;
        target.Status = item.Status;
        target.Condition = item.Condition;
        target.Description = item.Description?.Trim();
        target.Brand = item.Brand?.Trim();
        target.ModelNumber = item.ModelNumber?.Trim();
        target.SerialNumber = item.SerialNumber?.Trim();
        target.BarcodeNumber = item.BarcodeNumber?.Trim();
        target.CurrentQuantity = item.CurrentQuantity;
        target.Unit = item.Unit?.Trim();
        target.MinQuantity = item.MinQuantity;
        target.PurchaseDate = item.PurchaseDate;
        target.Retailer = item.Retailer?.Trim();
        target.PurchasePrice = item.PurchasePrice;
        target.EstimatedReplacementValue = item.EstimatedReplacementValue;
        target.ReturnWindowEndDate = item.ReturnWindowEndDate;
        target.WarrantyExpirationDate = item.WarrantyExpirationDate;
        target.WarrantyNotes = item.WarrantyNotes?.Trim();
        target.IsPrivate = item.IsPrivate;
        target.SharedWithUserIdsJson = ItemService.SerializeSharedUserIds(
            item.SharedWithUserIds,
            item.IsPrivate
        );
        target.Aliases = item.Aliases is { Count: > 0 } ? string.Join(", ", item.Aliases) : null;
        target.Tags = item.Tags is { Count: > 0 } ? string.Join(", ", item.Tags) : null;
        target.StagingTargetPrice = item.StagingTargetPrice;
        target.StagingListingNotes = item.StagingListingNotes?.Trim();
        target.StagedAt = item.StagedAt;
        target.DispositionReason = item.DispositionReason;
        target.DispositionNote = item.DispositionNote?.Trim();
        target.SalePrice = item.SalePrice;
        target.ArchivedAt = item.ArchivedAt;
        target.ReturnWindowAlertDismissedAt = item.ReturnWindowAlertDismissedAt;
        target.WarrantyAlertDismissedAt = item.WarrantyAlertDismissedAt;
        target.LastTouchedAt = DateTimeOffset.UtcNow;

        if (
            !string.IsNullOrWhiteSpace(item.HomeLocationShortCode)
            && locationCodeMap.TryGetValue(
                item.HomeLocationShortCode.Trim().ToUpperInvariant(),
                out var homeNode
            )
        )
        {
            target.HomeLocationId = homeNode.Id;
        }

        if (
            !string.IsNullOrWhiteSpace(item.CategoryName)
            && categoryMap.TryGetValue(item.CategoryName.Trim(), out var catNode)
        )
        {
            target.CategoryId = catNode.Id;
        }
    }

    private static void ApplyQrBinding(
        QrCode target,
        QrCodeExportRecord rec,
        Dictionary<string, LocationNode> locationCodeMap,
        Dictionary<string, InventoryItem> itemCodeMap,
        Guid userId
    )
    {
        target.LabelNote = rec.LabelNote?.Trim();
        target.PrintedCount = Math.Max(target.PrintedCount, rec.PrintedCount);

        if (
            rec.TargetType == QrTargetType.LocationNode
            && !string.IsNullOrWhiteSpace(rec.LocationShortCode)
            && locationCodeMap.TryGetValue(
                rec.LocationShortCode.Trim().ToUpperInvariant(),
                out var loc
            )
        )
        {
            target.TargetType = QrTargetType.LocationNode;
            target.LocationNodeId = loc.Id;
            target.ItemId = null;
            target.BoundAt ??= DateTimeOffset.UtcNow;
            target.BoundByUserId ??= userId;
        }
        else if (
            rec.TargetType == QrTargetType.Item
            && !string.IsNullOrWhiteSpace(rec.ItemShortCode)
            && itemCodeMap.TryGetValue(rec.ItemShortCode.Trim().ToUpperInvariant(), out var item)
        )
        {
            target.TargetType = QrTargetType.Item;
            target.ItemId = item.Id;
            target.LocationNodeId = null;
            target.BoundAt ??= DateTimeOffset.UtcNow;
            target.BoundByUserId ??= userId;
        }
        else
        {
            target.TargetType = QrTargetType.Unassigned;
            target.LocationNodeId = null;
            target.ItemId = null;
        }
    }

    private static async Task<Dictionary<string, byte[]>> ReadValidatedZipEntriesAsync(
        Stream zipStream,
        CancellationToken cancellationToken
    )
    {
        var entries = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);

        long totalRead = 0;
        var buffer = new byte[8192];

        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name) && entry.FullName.EndsWith('/'))
            {
                continue;
            }

            var normalizedPath = NormalizeArchivePath(entry.FullName);
            if (normalizedPath is null)
            {
                throw new InvalidDataException(
                    $"Unsafe archive entry path rejected: '{entry.FullName}'."
                );
            }

            if (entry.Length > MaxSingleZipEntryBytes)
            {
                throw new InvalidDataException(
                    $"Archive entry '{entry.FullName}' exceeds the 50 MB per-file limit."
                );
            }

            await using var entryStream = entry.Open();
            using var ms = new MemoryStream();

            while (true)
            {
                var read = await entryStream.ReadAsync(buffer, cancellationToken);
                if (read <= 0)
                {
                    break;
                }

                totalRead += read;
                if (ms.Length + read > MaxSingleZipEntryBytes)
                {
                    throw new InvalidDataException(
                        $"Archive entry '{entry.FullName}' exceeds the 50 MB decompressed limit."
                    );
                }
                if (totalRead > MaxTotalZipUncompressedBytes)
                {
                    throw new InvalidDataException(
                        "Archive uncompressed contents exceed the 100 MB safety limit."
                    );
                }

                ms.Write(buffer, 0, read);
            }

            entries[normalizedPath] = ms.ToArray();
        }

        return entries;
    }

    private static string? NormalizeArchivePath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return null;
        }

        var normalized = rawPath.Replace('\\', '/').TrimStart('/');
        if (
            normalized.Contains('\0')
            || normalized.StartsWith("../", StringComparison.Ordinal)
            || normalized.Contains("/../", StringComparison.Ordinal)
            || normalized.Equals("..", StringComparison.Ordinal)
            || Path.IsPathRooted(normalized)
        )
        {
            return null;
        }

        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(s => s is "." or ".."))
        {
            return null;
        }

        return string.Join('/', segments);
    }

    private static string SanitizeZipSegment(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(
            value.Select(c => invalid.Contains(c) || c == '/' || c == '\\' ? '_' : c).ToArray()
        ).Trim();
        return string.IsNullOrWhiteSpace(clean) ? "file" : clean;
    }

    private static ImportResultDto SingleErrorResult(
        bool dryRun,
        string entityType,
        string message
    ) =>
        new(
            dryRun,
            0,
            0,
            0,
            0,
            1,
            [new ImportRowPreviewDto(1, entityType, "", "", ImportRowAction.Error, message)]
        );

    private static string? GetCsvVal(
        IReadOnlyList<string> row,
        string canonicalFieldName,
        IReadOnlyDictionary<string, string>? columnMapping,
        Dictionary<string, int> headerIndexMap
    )
    {
        string lookupName = canonicalFieldName;
        if (columnMapping != null && columnMapping.TryGetValue(canonicalFieldName, out var mapped))
        {
            lookupName = mapped;
        }

        if (headerIndexMap.TryGetValue(lookupName, out var idx) && idx < row.Count)
        {
            var val = row[idx].Trim();
            return string.IsNullOrEmpty(val) ? null : val;
        }

        var normalized = NormalizeHeaderName(lookupName);
        if (headerIndexMap.TryGetValue(normalized, out var normIdx) && normIdx < row.Count)
        {
            var val = row[normIdx].Trim();
            return string.IsNullOrEmpty(val) ? null : val;
        }

        return null;
    }

    private static string NormalizeHeaderName(string raw)
    {
        return raw.Replace(" ", "").Replace("_", "").Replace("-", "").ToLowerInvariant();
    }

    private static List<List<string>> ParseCsvLines(string csv)
    {
        var result = new List<List<string>>();
        var currentRow = new List<string>();
        var currentCell = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < csv.Length; i++)
        {
            var c = csv[i];

            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < csv.Length && csv[i + 1] == '"')
                    {
                        currentCell.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    currentCell.Append(c);
                }
            }
            else
            {
                if (c == '"')
                {
                    inQuotes = true;
                }
                else if (c == ',')
                {
                    currentRow.Add(currentCell.ToString());
                    currentCell.Clear();
                }
                else if (c == '\r')
                {
                    // Ignore CR
                }
                else if (c == '\n')
                {
                    currentRow.Add(currentCell.ToString());
                    currentCell.Clear();
                    result.Add(currentRow);
                    currentRow = new List<string>();
                }
                else
                {
                    currentCell.Append(c);
                }
            }
        }

        if (currentCell.Length > 0 || currentRow.Count > 0)
        {
            currentRow.Add(currentCell.ToString());
            result.Add(currentRow);
        }

        return result;
    }

    private static string CsvEscape(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return "";
        }

        if (
            input.Contains(',')
            || input.Contains('"')
            || input.Contains('\n')
            || input.Contains('\r')
        )
        {
            return $"\"{input.Replace("\"", "\"\"")}\"";
        }

        return input;
    }

    private static List<LocationNode> OrderLocationsTopologically(List<LocationNode> locations)
    {
        var lookup = locations.ToDictionary(l => l.Id);
        int GetDepth(LocationNode loc)
        {
            var depth = 0;
            var cur = loc;
            while (cur.ParentId.HasValue && lookup.TryGetValue(cur.ParentId.Value, out var parent))
            {
                depth++;
                cur = parent;
            }
            return depth;
        }

        return locations.OrderBy(GetDepth).ThenBy(l => l.NodeType).ThenBy(l => l.Name).ToList();
    }

    private static List<string> ParseOptionsJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static List<string> ParseCommaSeparated(string? val)
    {
        if (string.IsNullOrWhiteSpace(val))
        {
            return [];
        }

        return val.Split(
                ',',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            )
            .ToList();
    }
}
