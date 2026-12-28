using App.Core.ActionCenter;
using App.Core.Authentication;
using App.Core.Exceptions;
using App.Core.Items;
using App.Core.QrCodes;
using App.Core.Storage;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class ItemService(
    AppDbContext dbContext,
    IFileStorageService fileStorageService,
    IWebhookEventService? webhookEventService = null
) : IItemService
{
    public async Task<IReadOnlyList<ItemDto>> GetItemsAsync(
        Guid userId,
        Guid? locationId = null,
        bool includeSubtreeLocations = false,
        Guid? categoryId = null,
        ItemType? itemType = null,
        ItemStatus? status = null,
        bool? lowStockOnly = null,
        string? search = null,
        CancellationToken cancellationToken = default
    )
    {
        var allLocations = await dbContext
            .LocationNodes.AsNoTracking()
            .ToListAsync(cancellationToken);
        var locationDict = allLocations.ToDictionary(l => l.Id);
        var accessibleLocationIds = ItemAccessHelper.ComputeAccessibleLocationIds(
            allLocations,
            userId
        );

        var query = dbContext
            .InventoryItems.AsNoTracking()
            .Include(i => i.Category)
            .Include(i => i.HomeLocation)
            .Include(i => i.ParentItem)
            .Include(i => i.AttributeValues)
            .Include(i => i.ChildItems)
            .AsQueryable();

        if (categoryId.HasValue)
        {
            query = query.Where(i => i.CategoryId == categoryId.Value);
        }

        if (itemType.HasValue)
        {
            query = query.Where(i => i.ItemType == itemType.Value);
        }

        if (status.HasValue)
        {
            query = query.Where(i => i.Status == status.Value);
        }
        else
        {
            query = query.Where(i => i.Status != ItemStatus.Archived);
        }

        if (locationId.HasValue)
        {
            if (includeSubtreeLocations)
            {
                var subtreeLocationIds = ItemAccessHelper.ComputeSubtreeLocationIds(
                    allLocations,
                    locationId.Value
                );
                subtreeLocationIds.IntersectWith(accessibleLocationIds);
                query = query.Where(i =>
                    i.HomeLocationId.HasValue && subtreeLocationIds.Contains(i.HomeLocationId.Value)
                );
            }
            else
            {
                if (!accessibleLocationIds.Contains(locationId.Value))
                {
                    return [];
                }

                query = query.Where(i => i.HomeLocationId == locationId.Value);
            }
        }

        if (lowStockOnly == true)
        {
            query = query.Where(i =>
                i.ItemType == ItemType.Quantity
                && (
                    (i.MinQuantity.HasValue && i.CurrentQuantity <= i.MinQuantity.Value)
                    || i.CurrentQuantity <= 0
                )
            );
        }

        var itemsList = await query.ToListAsync(cancellationToken);

        // Filter by spatial + SharedWithUserIds accessibility
        var accessibleItems = itemsList
            .Where(i => ItemAccessHelper.IsItemAccessible(i, userId, accessibleLocationIds))
            .ToList();

        // Search query filter
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            accessibleItems = accessibleItems
                .Where(i =>
                    i.Name.Contains(s, StringComparison.OrdinalIgnoreCase)
                    || i.ShortCode.Contains(s, StringComparison.OrdinalIgnoreCase)
                    || (i.Description?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (i.Brand?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (i.ModelNumber?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (i.SerialNumber?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (i.BarcodeNumber?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (i.Aliases?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (i.Tags?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)
                )
                .ToList();
        }

        // Fetch lightweight attachment counts and primary photo IDs without pulling 32 KB ExtractedText columns
        var itemIds = accessibleItems.Select(i => i.Id).ToList();
        var attachmentMeta =
            itemIds.Count == 0
                ? []
                : await dbContext
                    .ItemAttachments.AsNoTracking()
                    .Where(a => itemIds.Contains(a.ItemId))
                    .Select(a => new
                    {
                        a.Id,
                        a.ItemId,
                        a.AttachmentType,
                        a.IsPrimaryPhoto,
                    })
                    .ToListAsync(cancellationToken);

        var attachmentSummaryByItem = attachmentMeta
            .GroupBy(a => a.ItemId)
            .ToDictionary(
                g => g.Key,
                g =>
                    (
                        Count: g.Count(),
                        PrimaryPhotoId: (Guid?)(
                            g.FirstOrDefault(a => a.IsPrimaryPhoto)?.Id
                            ?? g.FirstOrDefault(a =>
                                a.AttachmentType == Core.Attachments.AttachmentType.Photo
                            )?.Id
                        )
                    )
            );

        return accessibleItems
            .Select(i =>
            {
                var summary = attachmentSummaryByItem.TryGetValue(i.Id, out var s)
                    ? s
                    : (Count: 0, PrimaryPhotoId: (Guid?)null);
                return MapToDto(i, locationDict, userId, summary.Count, summary.PrimaryPhotoId);
            })
            .OrderBy(i => i.Name)
            .ToList();
    }

    public async Task<ItemDto?> GetItemByIdAsync(
        Guid userId,
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var item = await dbContext
            .InventoryItems.AsNoTracking()
            .Include(i => i.Category)
            .Include(i => i.HomeLocation)
            .Include(i => i.ParentItem)
            .Include(i => i.AttributeValues)
            .Include(i => i.ChildItems)
            .Include(i => i.Attachments)
            .FirstOrDefaultAsync(i => i.Id == id, cancellationToken);

        if (item is null)
        {
            return null;
        }

        var allLocations = await dbContext
            .LocationNodes.AsNoTracking()
            .ToDictionaryAsync(l => l.Id, cancellationToken);

        if (!IsItemAccessible(item, userId, allLocations))
        {
            throw new ForbiddenException();
        }

        return MapToDto(item, allLocations, userId);
    }

    public async Task<ItemDto> CreateItemAsync(
        Guid userId,
        CreateItemRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var allLocations = await dbContext
            .LocationNodes.AsNoTracking()
            .ToDictionaryAsync(l => l.Id, cancellationToken);

        if (request.HomeLocationId.HasValue)
        {
            if (!allLocations.TryGetValue(request.HomeLocationId.Value, out var homeLoc))
            {
                throw new NotFoundException("Home location not found.");
            }

            if (!IsLocationAccessible(homeLoc, userId, allLocations))
            {
                throw new ForbiddenException();
            }
        }

        if (request.CategoryId.HasValue)
        {
            var catExists = await dbContext.Categories.AnyAsync(
                c => c.Id == request.CategoryId.Value,
                cancellationToken
            );
            if (!catExists)
            {
                throw new NotFoundException("Category not found.");
            }
        }

        if (request.ParentItemId.HasValue)
        {
            var parentItem = await dbContext.InventoryItems.FirstOrDefaultAsync(
                i => i.Id == request.ParentItemId.Value,
                cancellationToken
            );
            if (parentItem is null)
            {
                throw new NotFoundException("Parent item not found.");
            }
            if (!IsItemAccessible(parentItem, userId, allLocations))
            {
                throw new ForbiddenException();
            }
        }

        string shortCode;
        if (!string.IsNullOrWhiteSpace(request.ShortCode))
        {
            shortCode = ItemShortCodeGenerator.NormalizeShortCode(request.ShortCode);
            var exists = await dbContext.InventoryItems.AnyAsync(
                i => i.ShortCode == shortCode,
                cancellationToken
            );
            if (exists)
            {
                throw new ConflictException(
                    $"Short code '{shortCode}' is already in use.",
                    "Duplicate short code"
                );
            }
        }
        else
        {
            var existingCodes = await dbContext
                .InventoryItems.Select(i => i.ShortCode)
                .ToListAsync(cancellationToken);
            shortCode = ItemShortCodeGenerator.GenerateNextShortCode(existingCodes);
        }

        var item = new InventoryItem
        {
            Id = Guid.NewGuid(),
            ShortCode = shortCode,
            Name = request.Name.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description)
                ? null
                : request.Description.Trim(),
            Aliases = request.Aliases is { Count: > 0 }
                ? string.Join(
                    ", ",
                    request.Aliases.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim())
                )
                : null,
            Tags = request.Tags is { Count: > 0 }
                ? string.Join(
                    ", ",
                    request.Tags.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim())
                )
                : null,
            ItemType = request.ItemType,
            Status = ItemStatus.InPlace,
            Condition = request.Condition,
            HomeLocationId = request.HomeLocationId,
            CategoryId = request.CategoryId,
            ParentItemId = request.ParentItemId,
            Brand = string.IsNullOrWhiteSpace(request.Brand) ? null : request.Brand.Trim(),
            ModelNumber = string.IsNullOrWhiteSpace(request.ModelNumber)
                ? null
                : request.ModelNumber.Trim(),
            SerialNumber = string.IsNullOrWhiteSpace(request.SerialNumber)
                ? null
                : request.SerialNumber.Trim(),
            BarcodeNumber = string.IsNullOrWhiteSpace(request.BarcodeNumber)
                ? null
                : request.BarcodeNumber.Trim(),
            CurrentQuantity = request.CurrentQuantity,
            Unit = string.IsNullOrWhiteSpace(request.Unit) ? null : request.Unit.Trim(),
            MinQuantity = request.MinQuantity,
            PurchaseDate = request.PurchaseDate,
            Retailer = string.IsNullOrWhiteSpace(request.Retailer) ? null : request.Retailer.Trim(),
            PurchasePrice = request.PurchasePrice,
            EstimatedReplacementValue = request.EstimatedReplacementValue,
            ReturnWindowEndDate = request.ReturnWindowEndDate,
            WarrantyExpirationDate = request.WarrantyExpirationDate,
            WarrantyNotes = string.IsNullOrWhiteSpace(request.WarrantyNotes)
                ? null
                : request.WarrantyNotes.Trim(),
            IsPrivate = request.IsPrivate,
            SharedWithUserIdsJson = SerializeSharedUserIds(
                request.SharedWithUserIds,
                request.IsPrivate
            ),
            OwnerId = userId,
            LastTouchedAt = DateTimeOffset.UtcNow,
        };

        if (request.AttributeValues is { Count: > 0 })
        {
            foreach (var attr in request.AttributeValues)
            {
                item.AttributeValues.Add(
                    new ItemAttributeValue
                    {
                        Id = Guid.NewGuid(),
                        ItemId = item.Id,
                        AttributeTemplateId = attr.AttributeTemplateId,
                        AttributeName = attr.AttributeName.Trim(),
                        FieldType = attr.FieldType,
                        Unit = string.IsNullOrWhiteSpace(attr.Unit) ? null : attr.Unit.Trim(),
                        Value = attr.Value.Trim(),
                    }
                );
            }
        }

        dbContext.InventoryItems.Add(item);
        await dbContext.SaveChangesAsync(cancellationToken);

        return (await GetItemByIdAsync(userId, item.Id, cancellationToken))!;
    }

    public async Task<ItemDto?> UpdateItemAsync(
        Guid userId,
        Guid id,
        UpdateItemRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var allLocations = await dbContext
            .LocationNodes.AsNoTracking()
            .ToDictionaryAsync(l => l.Id, cancellationToken);

        var item = await dbContext
            .InventoryItems.Include(i => i.AttributeValues)
            .FirstOrDefaultAsync(i => i.Id == id, cancellationToken);

        if (item is null)
        {
            return null;
        }

        if (!IsItemAccessible(item, userId, allLocations))
        {
            throw new ForbiddenException();
        }

        if (request.HomeLocationId.HasValue)
        {
            if (!allLocations.TryGetValue(request.HomeLocationId.Value, out var homeLoc))
            {
                throw new NotFoundException("Home location not found.");
            }

            if (!IsLocationAccessible(homeLoc, userId, allLocations))
            {
                throw new ForbiddenException();
            }
        }

        if (request.CategoryId.HasValue)
        {
            var catExists = await dbContext.Categories.AnyAsync(
                c => c.Id == request.CategoryId.Value,
                cancellationToken
            );
            if (!catExists)
            {
                throw new NotFoundException("Category not found.");
            }
        }

        if (request.ParentItemId.HasValue)
        {
            if (request.ParentItemId.Value == id)
            {
                throw new ConflictException(
                    "An item cannot be its own parent/kit.",
                    "Invalid parent item"
                );
            }

            var parentItem = await dbContext.InventoryItems.FirstOrDefaultAsync(
                i => i.Id == request.ParentItemId.Value,
                cancellationToken
            );
            if (parentItem is null)
            {
                throw new NotFoundException("Parent item not found.");
            }
            if (!IsItemAccessible(parentItem, userId, allLocations))
            {
                throw new ForbiddenException();
            }
        }

        var nextSharedJson = SerializeSharedUserIds(request.SharedWithUserIds, request.IsPrivate);
        if (
            item.OwnerId != Guid.Empty
            && item.OwnerId != userId
            && (item.IsPrivate != request.IsPrivate || item.SharedWithUserIdsJson != nextSharedJson)
        )
        {
            throw new ForbiddenException(
                "Only the owner can change item privacy or sharing settings."
            );
        }

        if (request.IsPrivate && item.OwnerId == Guid.Empty)
        {
            item.OwnerId = userId;
        }

        item.Name = request.Name.Trim();
        item.ItemType = request.ItemType;
        item.HomeLocationId = request.HomeLocationId;
        item.CategoryId = request.CategoryId;
        item.ParentItemId = request.ParentItemId;
        item.Description = string.IsNullOrWhiteSpace(request.Description)
            ? null
            : request.Description.Trim();
        item.Aliases = request.Aliases is { Count: > 0 }
            ? string.Join(
                ", ",
                request.Aliases.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim())
            )
            : null;
        item.Tags = request.Tags is { Count: > 0 }
            ? string.Join(
                ", ",
                request.Tags.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim())
            )
            : null;
        item.Status = request.Status;
        item.Condition = request.Condition;
        item.Brand = string.IsNullOrWhiteSpace(request.Brand) ? null : request.Brand.Trim();
        item.ModelNumber = string.IsNullOrWhiteSpace(request.ModelNumber)
            ? null
            : request.ModelNumber.Trim();
        item.SerialNumber = string.IsNullOrWhiteSpace(request.SerialNumber)
            ? null
            : request.SerialNumber.Trim();
        item.BarcodeNumber = string.IsNullOrWhiteSpace(request.BarcodeNumber)
            ? null
            : request.BarcodeNumber.Trim();
        item.CurrentQuantity = request.CurrentQuantity;
        item.Unit = string.IsNullOrWhiteSpace(request.Unit) ? null : request.Unit.Trim();
        item.MinQuantity = request.MinQuantity;
        item.PurchaseDate = request.PurchaseDate;
        item.Retailer = string.IsNullOrWhiteSpace(request.Retailer)
            ? null
            : request.Retailer.Trim();
        item.PurchasePrice = request.PurchasePrice;
        item.EstimatedReplacementValue = request.EstimatedReplacementValue;
        if (item.ReturnWindowEndDate != request.ReturnWindowEndDate)
        {
            item.ReturnWindowAlertDismissedAt = null;
        }
        if (item.WarrantyExpirationDate != request.WarrantyExpirationDate)
        {
            item.WarrantyAlertDismissedAt = null;
        }
        item.ReturnWindowEndDate = request.ReturnWindowEndDate;
        item.WarrantyExpirationDate = request.WarrantyExpirationDate;
        item.WarrantyNotes = string.IsNullOrWhiteSpace(request.WarrantyNotes)
            ? null
            : request.WarrantyNotes.Trim();
        item.IsPrivate = request.IsPrivate;
        item.SharedWithUserIdsJson = SerializeSharedUserIds(
            request.SharedWithUserIds,
            request.IsPrivate
        );
        item.LastTouchedAt = DateTimeOffset.UtcNow;

        // Sync AttributeValues
        dbContext.ItemAttributeValues.RemoveRange(item.AttributeValues);
        item.AttributeValues.Clear();

        if (request.AttributeValues is { Count: > 0 })
        {
            foreach (var attr in request.AttributeValues)
            {
                item.AttributeValues.Add(
                    new ItemAttributeValue
                    {
                        Id = Guid.NewGuid(),
                        ItemId = item.Id,
                        AttributeTemplateId = attr.AttributeTemplateId,
                        AttributeName = attr.AttributeName.Trim(),
                        FieldType = attr.FieldType,
                        Unit = string.IsNullOrWhiteSpace(attr.Unit) ? null : attr.Unit.Trim(),
                        Value = attr.Value.Trim(),
                    }
                );
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        return (await GetItemByIdAsync(userId, item.Id, cancellationToken))!;
    }

    public async Task<ItemDto?> AdjustItemQuantityAsync(
        Guid userId,
        Guid id,
        AdjustItemQuantityRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var allLocations = await dbContext
            .LocationNodes.AsNoTracking()
            .ToDictionaryAsync(l => l.Id, cancellationToken);

        var item = await dbContext.InventoryItems.FirstOrDefaultAsync(
            i => i.Id == id,
            cancellationToken
        );

        if (item is null)
        {
            return null;
        }

        if (!IsItemAccessible(item, userId, allLocations))
        {
            throw new ForbiddenException();
        }

        var previousQuantity = item.CurrentQuantity;
        var wasLowStock = item.MinQuantity.HasValue && previousQuantity <= item.MinQuantity.Value;

        if (request.AbsoluteQuantity.HasValue)
        {
            item.CurrentQuantity = Math.Max(0, request.AbsoluteQuantity.Value);
        }
        else if (request.Delta.HasValue)
        {
            item.CurrentQuantity = Math.Max(0, item.CurrentQuantity + request.Delta.Value);
        }

        item.LastTouchedAt = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);

        var isNowLowStock =
            item.MinQuantity.HasValue && item.CurrentQuantity <= item.MinQuantity.Value;
        if (
            webhookEventService is not null
            && isNowLowStock
            && (!wasLowStock || item.CurrentQuantity < previousQuantity)
        )
        {
            var isPrivate =
                item.IsPrivate
                || ItemAccessHelper.IsLocationChainPrivate(item.HomeLocationId, allLocations);
            await webhookEventService.EmitEventAsync(
                new InventoryEventPayload(
                    EventName: "item.low_stock",
                    EventType: NotificationEventType.LowStockAlert,
                    Subject: $"Low Stock — {item.Name}",
                    MessageBody: $"{item.Name} ({item.ShortCode}) is at {item.CurrentQuantity} {item.Unit ?? "units"} (minimum: {item.MinQuantity}).",
                    ActorUserId: userId,
                    IsPrivateItem: isPrivate,
                    Metadata: new
                    {
                        itemId = item.Id,
                        shortCode = item.ShortCode,
                        name = item.Name,
                        currentQuantity = item.CurrentQuantity,
                        minQuantity = item.MinQuantity,
                        unit = item.Unit,
                    }
                ),
                cancellationToken
            );
        }

        return (await GetItemByIdAsync(userId, item.Id, cancellationToken))!;
    }

    public async Task<ItemDto?> DuplicateItemAsync(
        Guid userId,
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var allLocations = await dbContext
            .LocationNodes.AsNoTracking()
            .ToDictionaryAsync(l => l.Id, cancellationToken);

        var source = await dbContext
            .InventoryItems.Include(i => i.AttributeValues)
            .FirstOrDefaultAsync(i => i.Id == id, cancellationToken);

        if (source is null)
        {
            return null;
        }

        if (!IsItemAccessible(source, userId, allLocations))
        {
            throw new ForbiddenException();
        }

        var existingCodes = await dbContext
            .InventoryItems.Select(i => i.ShortCode)
            .ToListAsync(cancellationToken);
        var nextCode = ItemShortCodeGenerator.GenerateNextShortCode(existingCodes);

        var duplicate = new InventoryItem
        {
            Id = Guid.NewGuid(),
            ShortCode = nextCode,
            Name = $"{source.Name} (Copy)",
            Description = source.Description,
            Aliases = source.Aliases,
            Tags = source.Tags,
            ItemType = source.ItemType,
            Status = ItemStatus.InPlace,
            Condition = source.Condition,
            HomeLocationId = source.HomeLocationId,
            CategoryId = source.CategoryId,
            ParentItemId = source.ParentItemId,
            Brand = source.Brand,
            ModelNumber = source.ModelNumber,
            SerialNumber = null, // 1-of-1 serial numbers are cleared
            BarcodeNumber = source.BarcodeNumber,
            CurrentQuantity = source.CurrentQuantity,
            Unit = source.Unit,
            MinQuantity = source.MinQuantity,
            PurchaseDate = source.PurchaseDate,
            Retailer = source.Retailer,
            PurchasePrice = source.PurchasePrice,
            EstimatedReplacementValue = source.EstimatedReplacementValue,
            ReturnWindowEndDate = source.ReturnWindowEndDate,
            WarrantyExpirationDate = source.WarrantyExpirationDate,
            WarrantyNotes = source.WarrantyNotes,
            IsPrivate = source.IsPrivate,
            SharedWithUserIdsJson = source.SharedWithUserIdsJson,
            OwnerId = userId,
            LastTouchedAt = DateTimeOffset.UtcNow,
        };

        foreach (var attr in source.AttributeValues)
        {
            duplicate.AttributeValues.Add(
                new ItemAttributeValue
                {
                    Id = Guid.NewGuid(),
                    ItemId = duplicate.Id,
                    AttributeTemplateId = attr.AttributeTemplateId,
                    AttributeName = attr.AttributeName,
                    FieldType = attr.FieldType,
                    Unit = attr.Unit,
                    Value = attr.Value,
                }
            );
        }

        dbContext.InventoryItems.Add(duplicate);
        await dbContext.SaveChangesAsync(cancellationToken);

        return (await GetItemByIdAsync(userId, duplicate.Id, cancellationToken))!;
    }

    public async Task<bool> DeleteItemAsync(
        Guid userId,
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var allLocations = await dbContext
            .LocationNodes.AsNoTracking()
            .ToDictionaryAsync(l => l.Id, cancellationToken);

        var item = await dbContext
            .InventoryItems.Include(i => i.AttributeValues)
            .FirstOrDefaultAsync(i => i.Id == id, cancellationToken);

        if (item is null)
        {
            return false;
        }

        if (!IsItemAccessible(item, userId, allLocations))
        {
            throw new ForbiddenException();
        }

        var caller = await dbContext
            .Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.IsAdmin, u.Role })
            .FirstOrDefaultAsync(cancellationToken);

        var isAdmin =
            caller is not null
            && (
                caller.IsAdmin
                || string.Equals(caller.Role, AppRoles.Admin, StringComparison.OrdinalIgnoreCase)
            );

        if (!isAdmin && item.OwnerId != userId)
        {
            throw new ForbiddenException(
                "Only an administrator or the item's owner can permanently delete an inventory item."
            );
        }

        var hasChildren = await dbContext.InventoryItems.AnyAsync(
            i => i.ParentItemId == id,
            cancellationToken
        );
        if (hasChildren)
        {
            throw new ConflictException(
                "Cannot delete an item or kit that still contains member/nested child items.",
                "Item has child components"
            );
        }

        var attachments = await dbContext
            .ItemAttachments.Where(a => a.ItemId == id)
            .ToListAsync(cancellationToken);

        foreach (var att in attachments)
        {
            await fileStorageService.DeleteFileAsync(att.StorageRelativePath, cancellationToken);
            if (!string.IsNullOrWhiteSpace(att.ThumbnailRelativePath))
            {
                await fileStorageService.DeleteFileAsync(
                    att.ThumbnailRelativePath,
                    cancellationToken
                );
            }
        }

        var boundQrCodes = await dbContext
            .QrCodes.Where(q => q.ItemId == id)
            .ToListAsync(cancellationToken);
        foreach (var qr in boundQrCodes)
        {
            qr.TargetType = QrTargetType.Unassigned;
            qr.ItemId = null;
            qr.BoundAt = null;
            qr.BoundByUserId = null;
        }

        var loadoutItems = await dbContext
            .LoadoutItems.Where(li => li.ItemId == id)
            .ToListAsync(cancellationToken);
        dbContext.LoadoutItems.RemoveRange(loadoutItems);

        dbContext.InventoryItems.Remove(item);
        await dbContext.SaveChangesAsync(cancellationToken);

        return true;
    }

    public async Task<BulkUpdateItemsResultDto> BulkUpdateItemsAsync(
        Guid userId,
        BulkUpdateItemsRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.ItemIds is not { Count: > 0 })
        {
            throw new ArgumentException("At least one item ID must be provided.", nameof(request));
        }

        var distinctIds = request.ItemIds.Distinct().ToList();

        var allLocations = await dbContext
            .LocationNodes.AsNoTracking()
            .ToDictionaryAsync(l => l.Id, cancellationToken);

        if (request.UpdateHomeLocation && request.TargetHomeLocationId.HasValue)
        {
            if (!allLocations.TryGetValue(request.TargetHomeLocationId.Value, out var homeLoc))
            {
                throw new NotFoundException("Target home location not found.");
            }

            if (!IsLocationAccessible(homeLoc, userId, allLocations))
            {
                throw new ForbiddenException();
            }
        }

        if (request.UpdateCategory && request.TargetCategoryId.HasValue)
        {
            var catExists = await dbContext.Categories.AnyAsync(
                c => c.Id == request.TargetCategoryId.Value,
                cancellationToken
            );
            if (!catExists)
            {
                throw new NotFoundException("Target category not found.");
            }
        }

        var items = await dbContext
            .InventoryItems.Include(i => i.Category)
            .Include(i => i.HomeLocation)
            .Include(i => i.ParentItem)
            .Include(i => i.AttributeValues)
            .Include(i => i.ChildItems)
            .Include(i => i.Attachments)
            .Where(i => distinctIds.Contains(i.Id))
            .ToListAsync(cancellationToken);

        if (items.Count != distinctIds.Count)
        {
            throw new NotFoundException("One or more selected items were not found.");
        }

        foreach (var item in items)
        {
            if (!IsItemAccessible(item, userId, allLocations))
            {
                throw new ForbiddenException();
            }
        }

        var now = DateTimeOffset.UtcNow;
        var addTags = request
            .AddTags?.Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var removeTags = request
            .RemoveTags?.Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var item in items)
        {
            if (request.UpdateHomeLocation)
            {
                item.HomeLocationId = request.TargetHomeLocationId;
            }

            if (request.UpdateCategory)
            {
                item.CategoryId = request.TargetCategoryId;
            }

            if (addTags is { Count: > 0 } || removeTags is { Count: > 0 })
            {
                var existingTags = string.IsNullOrWhiteSpace(item.Tags)
                    ? new List<string>()
                    : item
                        .Tags.Split(
                            ',',
                            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                        )
                        .ToList();

                if (addTags is { Count: > 0 })
                {
                    foreach (var tag in addTags)
                    {
                        if (
                            !existingTags.Any(e =>
                                string.Equals(e, tag, StringComparison.OrdinalIgnoreCase)
                            )
                        )
                        {
                            existingTags.Add(tag);
                        }
                    }
                }

                if (removeTags is { Count: > 0 })
                {
                    existingTags = existingTags
                        .Where(e =>
                            !removeTags.Any(r =>
                                string.Equals(r, e, StringComparison.OrdinalIgnoreCase)
                            )
                        )
                        .ToList();
                }

                item.Tags = existingTags.Count > 0 ? string.Join(", ", existingTags) : null;
            }

            item.LastTouchedAt = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var reloadedItems = await dbContext
            .InventoryItems.AsNoTracking()
            .Include(i => i.Category)
            .Include(i => i.HomeLocation)
            .Include(i => i.ParentItem)
            .Include(i => i.AttributeValues)
            .Include(i => i.ChildItems)
            .Include(i => i.Attachments)
            .Where(i => distinctIds.Contains(i.Id))
            .ToListAsync(cancellationToken);

        var updatedDtos = reloadedItems.Select(i => MapToDto(i, allLocations, userId)).ToList();
        return new BulkUpdateItemsResultDto(updatedDtos.Count, updatedDtos);
    }

    private static bool IsItemAccessible(
        InventoryItem item,
        Guid userId,
        IReadOnlyDictionary<Guid, LocationNode> allLocations
    ) => ItemAccessHelper.IsItemAccessible(item, userId, allLocations);

    private static bool IsLocationAccessible(
        LocationNode node,
        Guid userId,
        IReadOnlyDictionary<Guid, LocationNode> allLocations
    ) => ItemAccessHelper.IsLocationAccessible(node, userId, allLocations);

    private static HashSet<Guid> GetLocationSubtreeIds(
        Guid rootId,
        IEnumerable<LocationNode> allLocations
    )
    {
        var childrenLookup = allLocations
            .Where(n => n.ParentId.HasValue)
            .GroupBy(n => n.ParentId!.Value)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());

        var result = new HashSet<Guid> { rootId };
        var queue = new Queue<Guid>();
        queue.Enqueue(rootId);

        while (queue.Count > 0)
        {
            var currentId = queue.Dequeue();
            if (childrenLookup.TryGetValue(currentId, out var childIds))
            {
                foreach (var childId in childIds)
                {
                    if (result.Add(childId))
                    {
                        queue.Enqueue(childId);
                    }
                }
            }
        }

        return result;
    }

    private static ItemDto MapToDto(
        InventoryItem item,
        IReadOnlyDictionary<Guid, LocationNode> allLocations,
        Guid userId,
        int? attachmentCountOverride = null,
        Guid? primaryPhotoIdOverride = null
    )
    {
        var aliases = !string.IsNullOrWhiteSpace(item.Aliases)
            ? item.Aliases.Split(
                ',',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            )
            : [];

        var tags = !string.IsNullOrWhiteSpace(item.Tags)
            ? item.Tags.Split(
                ',',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            )
            : [];

        string? homeLocationFullPath = null;
        if (
            item.HomeLocationId.HasValue
            && allLocations.TryGetValue(item.HomeLocationId.Value, out var homeLoc)
        )
        {
            var breadcrumbs = new List<string>();
            var cur = homeLoc;
            while (cur is not null)
            {
                breadcrumbs.Insert(0, cur.Name);
                if (!cur.ParentId.HasValue)
                {
                    break;
                }
                allLocations.TryGetValue(cur.ParentId.Value, out cur!);
            }
            homeLocationFullPath = string.Join(" > ", breadcrumbs);
        }

        var isLowStock =
            item.ItemType == ItemType.Quantity
            && (
                (item.MinQuantity.HasValue && item.CurrentQuantity <= item.MinQuantity.Value)
                || item.CurrentQuantity <= 0
            );

        var warnings = new List<string>();
        var childSummaries = new List<ItemChildSummaryDto>();

        if (item.ChildItems is { Count: > 0 })
        {
            foreach (var child in item.ChildItems)
            {
                if (!IsItemAccessible(child, userId, allLocations))
                {
                    continue;
                }

                var childLowStock =
                    child.ItemType == ItemType.Quantity
                    && (
                        (
                            child.MinQuantity.HasValue
                            && child.CurrentQuantity <= child.MinQuantity.Value
                        )
                        || child.CurrentQuantity <= 0
                    );

                string? childLocPath = null;
                if (
                    child.HomeLocationId.HasValue
                    && allLocations.TryGetValue(child.HomeLocationId.Value, out var cLoc)
                )
                {
                    childLocPath = cLoc.Name;
                }

                childSummaries.Add(
                    new ItemChildSummaryDto(
                        child.Id,
                        child.ShortCode,
                        child.Name,
                        child.ItemType,
                        child.Status,
                        child.Condition,
                        child.CurrentQuantity,
                        child.Unit,
                        child.MinQuantity,
                        childLowStock,
                        childLocPath
                    )
                );

                if (item.ItemType == ItemType.Kit)
                {
                    if (child.Condition == ItemCondition.Broken)
                    {
                        warnings.Add($"{child.Name} ({child.ShortCode}) is marked Broken");
                    }
                    else if (child.Status != ItemStatus.InPlace)
                    {
                        warnings.Add(
                            $"{child.Name} ({child.ShortCode}) is currently {child.Status}"
                        );
                    }
                    else if (childLowStock)
                    {
                        warnings.Add(
                            $"{child.Name} ({child.ShortCode}) is low or out of stock ({child.CurrentQuantity} {child.Unit ?? "units"})"
                        );
                    }
                }
            }
        }

        var isIncompleteKit = item.ItemType == ItemType.Kit && warnings.Count > 0;

        var attributeValues = item
            .AttributeValues.Select(v => new ItemAttributeValueDto(
                v.Id,
                v.AttributeTemplateId,
                v.AttributeName,
                v.FieldType,
                v.Unit,
                v.Value
            ))
            .ToList();

        var attachmentCount = attachmentCountOverride ?? item.Attachments.Count;
        var primaryPhoto = attachmentCountOverride.HasValue
            ? primaryPhotoIdOverride
            : (
                item.Attachments.FirstOrDefault(a => a.IsPrimaryPhoto)?.Id
                ?? item.Attachments.FirstOrDefault(a =>
                    a.AttachmentType == Core.Attachments.AttachmentType.Photo
                )?.Id
            );

        var isOverdueLoan =
            item.Status == ItemStatus.LoanedOut
            && item.CheckoutDueAt.HasValue
            && item.CheckoutDueAt.Value < DateTimeOffset.UtcNow;

        var sharedWithUserIds = DeserializeSharedUserIds(item.SharedWithUserIdsJson);

        return new ItemDto(
            item.Id,
            item.ShortCode,
            item.Name,
            item.Description,
            aliases,
            tags,
            item.ItemType,
            item.Status,
            item.Condition,
            item.HomeLocationId,
            item.HomeLocation?.Name,
            item.HomeLocation?.ShortCode,
            homeLocationFullPath,
            item.CategoryId,
            item.Category?.Name,
            item.ParentItemId,
            item.ParentItem?.Name,
            item.Brand,
            item.ModelNumber,
            item.SerialNumber,
            item.CurrentQuantity,
            item.Unit,
            item.MinQuantity,
            isLowStock,
            isIncompleteKit,
            warnings,
            item.PurchaseDate,
            item.Retailer,
            item.PurchasePrice,
            item.EstimatedReplacementValue,
            item.ReturnWindowEndDate,
            item.WarrantyExpirationDate,
            item.WarrantyNotes,
            item.IsPrivate,
            item.OwnerId,
            attributeValues,
            childSummaries,
            item.LastTouchedAt,
            item.CreatedAt,
            item.ModifiedAt,
            attachmentCount,
            primaryPhoto,
            item.BarcodeNumber,
            item.CheckedOutByUserId,
            item.CheckedOutByUsername,
            item.CheckedOutToBorrower,
            item.CheckedOutBorrowerContact,
            item.CheckoutNote,
            item.CheckedOutAt,
            item.CheckoutDueAt,
            isOverdueLoan,
            item.ActiveLoadoutId,
            item.ActiveLoadoutName,
            item.StagingTargetPrice,
            item.StagingListingNotes,
            item.StagedAt,
            item.DispositionReason,
            item.DispositionNote,
            item.SalePrice,
            item.ArchivedAt,
            item.ArchivedByUserId,
            item.ArchivedByUsername,
            sharedWithUserIds
        );
    }

    public static string? SerializeSharedUserIds(IReadOnlyList<Guid>? userIds, bool isPrivate)
    {
        if (!isPrivate || userIds is null || userIds.Count == 0)
        {
            return null;
        }

        var distinct = userIds.Where(id => id != Guid.Empty).Distinct().ToList();
        return distinct.Count > 0 ? System.Text.Json.JsonSerializer.Serialize(distinct) : null;
    }

    public static IReadOnlyList<Guid> DeserializeSharedUserIds(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<List<Guid>>(json) ?? [];
        }
        catch
        {
            return [];
        }
    }
}
