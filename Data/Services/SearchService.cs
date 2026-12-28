using App.Core.Attachments;
using App.Core.Items;
using App.Core.Locations;
using App.Core.Search;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class SearchService(AppDbContext dbContext) : ISearchService
{
    private sealed record AttachmentSearchMeta(
        Guid Id,
        Guid ItemId,
        AttachmentType AttachmentType,
        bool IsPrimaryPhoto,
        string FileName,
        string? Notes,
        string? ExtractedText
    );

    public async Task<SmartSearchResponseDto> SearchAsync(
        Guid userId,
        SmartSearchQuery searchQuery,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(searchQuery);

        var allLocations = await dbContext
            .LocationNodes.AsNoTracking()
            .ToListAsync(cancellationToken);

        var locationMap = allLocations.ToDictionary(n => n.Id);
        var accessibleLocationIds = ItemAccessHelper.ComputeAccessibleLocationIds(
            allLocations,
            userId
        );

        HashSet<Guid>? subtreeLocationIds = null;
        if (searchQuery.LocationId.HasValue)
        {
            var targetId = searchQuery.LocationId.Value;
            if (!accessibleLocationIds.Contains(targetId))
            {
                return new SmartSearchResponseDto(
                    searchQuery.Query ?? string.Empty,
                    Array.Empty<LocationSearchHitDto>(),
                    Array.Empty<ItemDto>(),
                    Array.Empty<ItemDto>(),
                    0
                );
            }

            subtreeLocationIds = ItemAccessHelper.ComputeSubtreeLocationIds(allLocations, targetId);
            subtreeLocationIds.IntersectWith(accessibleLocationIds);
        }

        var rawQuery = searchQuery.Query?.Trim() ?? string.Empty;

        var isItemSpecificSearch =
            searchQuery.CategoryId.HasValue
            || searchQuery.ItemType.HasValue
            || searchQuery.Status.HasValue
            || searchQuery.OutOfPlaceOnly
            || searchQuery.LowStockOnly
            || !string.IsNullOrWhiteSpace(searchQuery.AttributeName);

        var matchingLocations = new List<LocationSearchHitDto>();
        if (!isItemSpecificSearch)
        {
            // Fetch non-archived item counts grouped by HomeLocationId in one query (eliminates N+1)
            var rawLocationItems = await dbContext
                .InventoryItems.AsNoTracking()
                .Where(i => i.HomeLocationId.HasValue && i.Status != ItemStatus.Archived)
                .Select(i => new
                {
                    HomeLocationId = i.HomeLocationId!.Value,
                    i.IsPrivate,
                    i.OwnerId,
                    i.SharedWithUserIdsJson,
                })
                .ToListAsync(cancellationToken);

            var itemCountByLocation = rawLocationItems
                .Where(i =>
                    ItemAccessHelper.IsItemDirectlyAccessible(
                        i.IsPrivate,
                        i.OwnerId,
                        i.SharedWithUserIdsJson,
                        userId
                    )
                )
                .GroupBy(i => i.HomeLocationId)
                .ToDictionary(g => g.Key, g => g.Count());

            var childCountByLocation = allLocations
                .Where(c => c.ParentId.HasValue && accessibleLocationIds.Contains(c.Id))
                .GroupBy(c => c.ParentId!.Value)
                .ToDictionary(g => g.Key, g => g.Count());

            var candidateLocations = allLocations.Where(l =>
                accessibleLocationIds.Contains(l.Id)
                && (subtreeLocationIds == null || subtreeLocationIds.Contains(l.Id))
            );

            var scoredLocations = new List<(LocationSearchHitDto Hit, int Score)>();
            foreach (var loc in candidateLocations)
            {
                var fullPath = BuildFullPath(loc, locationMap);
                var score = SearchQueryMatcher.RankDirectField;

                if (!string.IsNullOrWhiteSpace(rawQuery))
                {
                    score = SearchQueryMatcher.ScoreEntityMatch(
                        rawQuery,
                        loc.ShortCode,
                        loc.Name,
                        [loc.Description, loc.ContainerStyle, loc.ColorLabel, fullPath]
                    );

                    if (score == SearchQueryMatcher.NoMatch)
                    {
                        continue;
                    }
                }

                scoredLocations.Add(
                    (
                        new LocationSearchHitDto(
                            loc.Id,
                            loc.ParentId,
                            loc.Name,
                            loc.Description,
                            loc.NodeType,
                            loc.ShortCode,
                            loc.Icon,
                            loc.ContainerStyle,
                            loc.PrimaryColor,
                            loc.AccentColor,
                            loc.ColorLabel,
                            loc.IsPrivate,
                            fullPath,
                            itemCountByLocation.GetValueOrDefault(loc.Id, 0),
                            childCountByLocation.GetValueOrDefault(loc.Id, 0)
                        ),
                        score
                    )
                );
            }

            matchingLocations = scoredLocations
                .OrderBy(x => x.Score)
                .ThenBy(x => x.Hit.NodeType)
                .ThenBy(x => x.Hit.Name, StringComparer.OrdinalIgnoreCase)
                .Select(x => x.Hit)
                .Take(25)
                .ToList();
        }

        // Push structural/facet predicates into SQL before loading items
        var itemQuery = dbContext
            .InventoryItems.AsNoTracking()
            .Include(x => x.Category)
            .Include(x => x.ParentItem)
            .Include(x => x.AttributeValues)
            .Include(x => x.ChildItems)
            .AsQueryable();

        if (searchQuery.OwnerUserId.HasValue)
        {
            itemQuery = itemQuery.Where(i => i.OwnerId == searchQuery.OwnerUserId.Value);
        }

        if (subtreeLocationIds != null)
        {
            itemQuery = itemQuery.Where(i =>
                i.HomeLocationId.HasValue && subtreeLocationIds.Contains(i.HomeLocationId.Value)
            );
        }

        if (searchQuery.CategoryId.HasValue)
        {
            itemQuery = itemQuery.Where(i => i.CategoryId == searchQuery.CategoryId.Value);
        }

        if (searchQuery.ItemType.HasValue)
        {
            itemQuery = itemQuery.Where(i => i.ItemType == searchQuery.ItemType.Value);
        }

        if (searchQuery.Status.HasValue)
        {
            itemQuery = itemQuery.Where(i => i.Status == searchQuery.Status.Value);
        }
        else if (!searchQuery.IncludeArchived)
        {
            itemQuery = itemQuery.Where(i => i.Status != ItemStatus.Archived);
        }

        if (searchQuery.OutOfPlaceOnly)
        {
            itemQuery = itemQuery.Where(i =>
                i.Status == ItemStatus.InUse || i.Status == ItemStatus.LoanedOut
            );
        }

        if (searchQuery.LowStockOnly)
        {
            itemQuery = itemQuery.Where(i =>
                i.ItemType == ItemType.Quantity
                && i.MinQuantity.HasValue
                && i.CurrentQuantity <= i.MinQuantity.Value
            );
        }

        if (!string.IsNullOrWhiteSpace(searchQuery.AttributeName))
        {
            var targetAttrLower = searchQuery.AttributeName.Trim().ToLower();
            itemQuery = itemQuery.Where(i =>
                i.AttributeValues.Any(av => av.AttributeName.ToLower() == targetAttrLower)
            );
        }

        var prefilteredItems = await itemQuery.ToListAsync(cancellationToken);

        var candidateItems = prefilteredItems
            .Where(i =>
            {
                if (!ItemAccessHelper.IsItemAccessible(i, userId, accessibleLocationIds))
                {
                    return false;
                }

                if (!string.IsNullOrWhiteSpace(searchQuery.AttributeName))
                {
                    var targetAttr = searchQuery.AttributeName.Trim();
                    var matchingVal = i.AttributeValues.FirstOrDefault(av =>
                        av.AttributeName.Equals(targetAttr, StringComparison.OrdinalIgnoreCase)
                    );

                    if (matchingVal == null)
                    {
                        return false;
                    }

                    if (
                        !string.IsNullOrWhiteSpace(searchQuery.AttributeValue)
                        && !matchingVal.Value.Contains(
                            searchQuery.AttributeValue.Trim(),
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    {
                        return false;
                    }

                    if (
                        searchQuery.AttributeMinNumber.HasValue
                        || searchQuery.AttributeMaxNumber.HasValue
                    )
                    {
                        if (!decimal.TryParse(matchingVal.Value, out var numVal))
                        {
                            return false;
                        }

                        if (
                            searchQuery.AttributeMinNumber.HasValue
                            && numVal < searchQuery.AttributeMinNumber.Value
                        )
                        {
                            return false;
                        }

                        if (
                            searchQuery.AttributeMaxNumber.HasValue
                            && numVal > searchQuery.AttributeMaxNumber.Value
                        )
                        {
                            return false;
                        }
                    }
                }

                return true;
            })
            .ToList();

        // Project attachment metadata; only pull 32 KB ExtractedText column when requested & searching
        var candidateIds = candidateItems.Select(i => i.Id).ToList();
        var includeExtractedText =
            searchQuery.IncludeAttachmentText && !string.IsNullOrWhiteSpace(rawQuery);

        var attachmentRows =
            candidateIds.Count == 0
                ? []
                : await dbContext
                    .ItemAttachments.AsNoTracking()
                    .Where(a => candidateIds.Contains(a.ItemId))
                    .Select(a => new AttachmentSearchMeta(
                        a.Id,
                        a.ItemId,
                        a.AttachmentType,
                        a.IsPrimaryPhoto,
                        a.FileName,
                        a.Notes,
                        includeExtractedText ? a.ExtractedText : null
                    ))
                    .ToListAsync(cancellationToken);

        var attachmentsByItem = attachmentRows
            .GroupBy(a => a.ItemId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<AttachmentSearchMeta>)g.ToList());

        var activeScored = new List<(ItemDto Dto, int Score)>();
        var archivedDtos = new List<ItemDto>();

        foreach (var itm in candidateItems)
        {
            var itemAtts = attachmentsByItem.GetValueOrDefault(itm.Id, []);
            var score = SearchQueryMatcher.RankDirectField;

            if (!string.IsNullOrWhiteSpace(rawQuery))
            {
                var homePath =
                    itm.HomeLocationId.HasValue
                    && locationMap.TryGetValue(itm.HomeLocationId.Value, out var loc)
                        ? BuildFullPath(loc, locationMap)
                        : string.Empty;

                var directFields = new List<string?>(
                    16 + itm.AttributeValues.Count * 2 + itemAtts.Count * 2
                )
                {
                    itm.Description,
                    itm.Aliases,
                    itm.Tags,
                    itm.Brand,
                    itm.ModelNumber,
                    itm.SerialNumber,
                    itm.BarcodeNumber,
                    itm.Category?.Name,
                    homePath,
                    itm.DispositionNote,
                    itm.StagingListingNotes,
                };

                foreach (var av in itm.AttributeValues)
                {
                    directFields.Add(av.AttributeName);
                    directFields.Add(av.Value);
                }

                foreach (var a in itemAtts)
                {
                    directFields.Add(a.FileName);
                    if (!string.IsNullOrWhiteSpace(a.Notes))
                    {
                        directFields.Add(a.Notes);
                    }
                }

                var attachmentTexts = includeExtractedText
                    ? itemAtts
                        .Where(a => !string.IsNullOrWhiteSpace(a.ExtractedText))
                        .Select(a => a.ExtractedText)
                        .ToList()
                    : null;

                score = SearchQueryMatcher.ScoreEntityMatch(
                    rawQuery,
                    itm.ShortCode,
                    itm.Name,
                    directFields,
                    attachmentTexts
                );

                if (score == SearchQueryMatcher.NoMatch)
                {
                    continue;
                }
            }

            var dto = MapItemToDto(itm, itemAtts, locationMap, userId, accessibleLocationIds);

            if (itm.Status == ItemStatus.Archived)
            {
                if (searchQuery.Status == ItemStatus.Archived)
                {
                    activeScored.Add((dto, score));
                }
                else if (searchQuery.IncludeArchived)
                {
                    archivedDtos.Add(dto);
                }
            }
            else
            {
                activeScored.Add((dto, score));
            }
        }

        var activeDtos = activeScored
            .OrderBy(x => x.Score)
            .ThenBy(x => x.Dto.Name, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Dto)
            .ToList();

        archivedDtos = archivedDtos.OrderByDescending(i => i.ModifiedAt).ToList();

        var total = matchingLocations.Count + activeDtos.Count + archivedDtos.Count;

        return new SmartSearchResponseDto(
            rawQuery,
            matchingLocations,
            activeDtos,
            archivedDtos,
            total
        );
    }

    private static string BuildFullPath(
        LocationNode node,
        IReadOnlyDictionary<Guid, LocationNode> nodeMap
    )
    {
        var parts = new List<string> { node.Name };
        var current = node.ParentId.HasValue
            ? nodeMap.GetValueOrDefault(node.ParentId.Value)
            : null;

        while (current != null)
        {
            parts.Add(current.Name);
            current = current.ParentId.HasValue
                ? nodeMap.GetValueOrDefault(current.ParentId.Value)
                : null;
        }

        parts.Reverse();
        return string.Join(" > ", parts);
    }

    private static ItemDto MapItemToDto(
        InventoryItem item,
        IReadOnlyList<AttachmentSearchMeta> attachments,
        IReadOnlyDictionary<Guid, LocationNode> locationMap,
        Guid userId,
        IReadOnlySet<Guid> accessibleLocationIds
    )
    {
        var aliases = (item.Aliases ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        var tags = (item.Tags ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        var homeNode = item.HomeLocationId.HasValue
            ? locationMap.GetValueOrDefault(item.HomeLocationId.Value)
            : null;

        var fullPath = homeNode != null ? BuildFullPath(homeNode, locationMap) : null;

        var isLowStock =
            item.ItemType == ItemType.Quantity
            && item.MinQuantity.HasValue
            && item.CurrentQuantity <= item.MinQuantity.Value;

        var accessibleChildren = item
            .ChildItems.Where(c =>
                ItemAccessHelper.IsItemAccessible(c, userId, accessibleLocationIds)
            )
            .ToList();
        var (isIncompleteKit, warnings) = CalculateKitStatus(item, accessibleChildren);

        var primaryPhoto =
            attachments.FirstOrDefault(a => a.IsPrimaryPhoto)?.Id
            ?? attachments.FirstOrDefault(a => a.AttachmentType == AttachmentType.Photo)?.Id;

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
            homeNode?.Name,
            homeNode?.ShortCode,
            fullPath,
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
            item.AttributeValues.Select(v => new ItemAttributeValueDto(
                    v.Id,
                    v.AttributeTemplateId,
                    v.AttributeName,
                    v.FieldType,
                    v.Unit,
                    v.Value
                ))
                .ToList(),
            accessibleChildren
                .Select(c =>
                {
                    var childLowStock =
                        c.ItemType == ItemType.Quantity
                        && c.MinQuantity.HasValue
                        && c.CurrentQuantity <= c.MinQuantity.Value;
                    var childNode = c.HomeLocationId.HasValue
                        ? locationMap.GetValueOrDefault(c.HomeLocationId.Value)
                        : null;
                    return new ItemChildSummaryDto(
                        c.Id,
                        c.ShortCode,
                        c.Name,
                        c.ItemType,
                        c.Status,
                        c.Condition,
                        c.CurrentQuantity,
                        c.Unit,
                        c.MinQuantity,
                        childLowStock,
                        childNode != null ? BuildFullPath(childNode, locationMap) : null
                    );
                })
                .ToList(),
            item.LastTouchedAt,
            item.CreatedAt,
            item.ModifiedAt,
            attachments.Count,
            primaryPhoto,
            item.BarcodeNumber,
            item.CheckedOutByUserId,
            item.CheckedOutByUsername,
            item.CheckedOutToBorrower,
            item.CheckedOutBorrowerContact,
            item.CheckoutNote,
            item.CheckedOutAt,
            item.CheckoutDueAt,
            item.Status == ItemStatus.LoanedOut
                && item.CheckoutDueAt.HasValue
                && item.CheckoutDueAt.Value < DateTimeOffset.UtcNow,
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
            ItemService.DeserializeSharedUserIds(item.SharedWithUserIdsJson)
        );
    }

    private static (bool IsIncomplete, IReadOnlyList<string> Warnings) CalculateKitStatus(
        InventoryItem item,
        IReadOnlyList<InventoryItem> accessibleChildren
    )
    {
        if (item.ItemType != ItemType.Kit || accessibleChildren.Count == 0)
        {
            return (false, Array.Empty<string>());
        }

        var warnings = new List<string>();

        foreach (var child in accessibleChildren)
        {
            if (child.Condition == ItemCondition.Broken)
            {
                warnings.Add($"Item '{child.Name}' ({child.ShortCode}) is Broken.");
            }

            if (child.Status != ItemStatus.InPlace)
            {
                warnings.Add(
                    $"Item '{child.Name}' ({child.ShortCode}) is not In Place (Status: {child.Status})."
                );
            }

            if (child.ItemType == ItemType.Quantity)
            {
                if (child.CurrentQuantity <= 0)
                {
                    warnings.Add($"Consumable '{child.Name}' ({child.ShortCode}) is Out of Stock.");
                }
                else if (
                    child.MinQuantity.HasValue
                    && child.CurrentQuantity <= child.MinQuantity.Value
                )
                {
                    warnings.Add($"Consumable '{child.Name}' ({child.ShortCode}) is Low Stock.");
                }
            }
        }

        return (warnings.Count > 0, warnings);
    }
}
