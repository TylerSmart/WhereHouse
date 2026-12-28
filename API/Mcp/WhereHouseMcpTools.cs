using System.ComponentModel;
using System.Security.Claims;
using App.Core.ActionCenter;
using App.Core.Attachments;
using App.Core.Categories;
using App.Core.Checkouts;
using App.Core.Exceptions;
using App.Core.Intake;
using App.Core.Interfaces;
using App.Core.Items;
using App.Core.Lifecycle;
using App.Core.Loadouts;
using App.Core.Locations;
using App.Core.Maintenance;
using App.Core.Search;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace App.API.Mcp;

[McpServerToolType]
public sealed class WhereHouseMcpTools(
    ILocationService locationService,
    ICategoryService categoryService,
    IItemService itemService,
    ISearchService searchService,
    IRapidIntakeService rapidIntakeService,
    ICheckoutService checkoutService,
    ILoadoutService loadoutService,
    IActionCenterService actionCenterService,
    IMaintenanceService maintenanceService,
    IAttachmentService attachmentService,
    ILifecycleService lifecycleService,
    IUserContext userContext
)
{
    private Guid CurrentUserId => Guid.Parse(userContext.UserId);

    [McpServerTool(
        Name = "list_locations",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "List storage locations and movable containers visible to the authenticated user."
    )]
    public Task<CallToolResult> ListLocationsAsync(
        [Description("Optional search filter for location name, description, or short code")]
            string? search = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await locationService.GetLocationNodesAsync(
                    CurrentUserId,
                    includeAllDepths: true,
                    search: search,
                    cancellationToken: cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "get_location_tree",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Get the full hierarchical storage location and container tree visible to the authenticated user."
    )]
    public Task<CallToolResult> GetLocationTreeAsync(
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () => await locationService.GetLocationTreeAsync(CurrentUserId, cancellationToken)
        );
    }

    [McpServerTool(
        Name = "create_location",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Create a new fixed storage location (room, shelf, rack) or movable container (bin, tote, box)."
    )]
    public Task<CallToolResult> CreateLocationAsync(
        [Description("Location or container name (max 150 chars)")] string name,
        [Description("Optional parent location ID (Guid)")] Guid? parentId = null,
        [Description("FixedLocation (default) or MovableContainer")]
            LocationNodeType nodeType = LocationNodeType.FixedLocation,
        [Description("Optional description")] string? description = null,
        [Description("Optional Material Symbol icon name")] string? icon = null,
        [Description("Set true for private locations visible only to the creator")]
            bool isPrivate = false,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                if (string.IsNullOrWhiteSpace(name))
                {
                    throw new DomainValidationException(
                        "Location name cannot be empty.",
                        "Invalid location name"
                    );
                }

                return await locationService.CreateLocationNodeAsync(
                    CurrentUserId,
                    new CreateLocationNodeRequest(
                        Name: name.Trim(),
                        NodeType: nodeType,
                        ParentId: parentId,
                        Description: description,
                        Icon: icon,
                        IsPrivate: isPrivate
                    ),
                    cancellationToken
                );
            }
        );
    }

    [McpServerTool(
        Name = "move_location",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Move a storage location or movable container under a new parent (or null for root)."
    )]
    public Task<CallToolResult> MoveLocationAsync(
        [Description("Location ID (Guid) to move")] Guid locationId,
        [Description("New parent location ID (Guid), or null to move to root level")]
            Guid? newParentId = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await locationService.MoveLocationNodeAsync(
                    CurrentUserId,
                    locationId,
                    new MoveLocationNodeRequest(newParentId),
                    cancellationToken
                ) ?? throw new NotFoundException($"Location node '{locationId}' was not found.")
        );
    }

    [McpServerTool(
        Name = "list_categories",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("List item categories and custom attribute templates.")]
    public Task<CallToolResult> ListCategoriesAsync(
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () => await categoryService.GetCategoriesAsync(CurrentUserId, cancellationToken)
        );
    }

    [McpServerTool(
        Name = "create_category",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description("Create a new inventory category.")]
    public Task<CallToolResult> CreateCategoryAsync(
        [Description("Category name (max 100 chars)")] string name,
        [Description("Optional parent category ID (Guid)")] Guid? parentId = null,
        [Description("Optional description")] string? description = null,
        [Description("Optional icon name")] string? icon = null,
        [Description("Optional hex color")] string? color = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                if (string.IsNullOrWhiteSpace(name))
                {
                    throw new DomainValidationException(
                        "Category name cannot be empty.",
                        "Invalid category name"
                    );
                }

                return await categoryService.CreateCategoryAsync(
                    CurrentUserId,
                    new CreateCategoryRequest(
                        Name: name.Trim(),
                        ParentId: parentId,
                        Description: description,
                        Icon: icon,
                        Color: color
                    ),
                    cancellationToken
                );
            }
        );
    }

    [McpServerTool(
        Name = "list_items",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("List inventory items visible to the authenticated user.")]
    public Task<CallToolResult> ListItemsAsync(
        [Description("Optional location or container ID to filter by")] Guid? locationId = null,
        [Description("Set true to return only low-stock items")] bool? lowStockOnly = null,
        [Description("Optional search text for item name, short code, brand, or tags")]
            string? search = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await itemService.GetItemsAsync(
                    CurrentUserId,
                    locationId: locationId,
                    includeSubtreeLocations: true,
                    lowStockOnly: lowStockOnly,
                    search: search,
                    cancellationToken: cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "get_item",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("Get detailed information for a single inventory item by ID.")]
    public Task<CallToolResult> GetItemAsync(
        [Description("Inventory item unique ID (Guid)")] Guid itemId,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await itemService.GetItemByIdAsync(CurrentUserId, itemId, cancellationToken)
                ?? throw new NotFoundException($"Inventory item '{itemId}' was not found.")
        );
    }

    [McpServerTool(
        Name = "create_item",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description("Create a new inventory item for the authenticated user.")]
    public Task<CallToolResult> CreateItemAsync(
        [Description("Name of the inventory item (max 200 chars)")] string name,
        [Description("Optional home location or container ID (Guid)")] Guid? homeLocationId = null,
        [Description("Optional description (max 2000 chars)")] string? description = null,
        [Description("Optional initial quantity (defaults to 1)")] decimal? quantity = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                if (string.IsNullOrWhiteSpace(name))
                {
                    throw new DomainValidationException(
                        "Item name cannot be empty.",
                        "Invalid item name"
                    );
                }

                return await itemService.CreateItemAsync(
                    CurrentUserId,
                    new CreateItemRequest(
                        Name: name.Trim(),
                        HomeLocationId: homeLocationId,
                        Description: description,
                        CurrentQuantity: quantity ?? 1m
                    ),
                    cancellationToken
                );
            }
        );
    }

    [McpServerTool(
        Name = "update_item",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Update fields on an existing inventory item (omitted parameters keep their current values)."
    )]
    public Task<CallToolResult> UpdateItemAsync(
        [Description("Inventory item ID (Guid)")] Guid itemId,
        [Description("Updated item name")] string? name = null,
        [Description("Updated home location or container ID")] Guid? homeLocationId = null,
        [Description("Updated category ID")] Guid? categoryId = null,
        [Description("Updated description")] string? description = null,
        [Description("Updated brand")] string? brand = null,
        [Description("Updated model number")] string? modelNumber = null,
        [Description("Updated serial number")] string? serialNumber = null,
        [Description("Updated condition")] ItemCondition? condition = null,
        [Description("Updated quantity")] decimal? currentQuantity = null,
        [Description("Updated unit label (e.g. pcs, ft)")] string? unit = null,
        [Description("Updated low-stock threshold")] decimal? minQuantity = null,
        [Description("Updated retailer name")] string? retailer = null,
        [Description("Updated barcode/UPC/ISBN")] string? barcodeNumber = null,
        [Description("Updated privacy flag")] bool? isPrivate = null,
        [Description("Updated tags list")] IReadOnlyList<string>? tags = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                var existing =
                    await itemService.GetItemByIdAsync(CurrentUserId, itemId, cancellationToken)
                    ?? throw new NotFoundException($"Inventory item '{itemId}' was not found.");

                var request = new UpdateItemRequest(
                    Name: string.IsNullOrWhiteSpace(name) ? existing.Name : name.Trim(),
                    ItemType: existing.ItemType,
                    HomeLocationId: homeLocationId ?? existing.HomeLocationId,
                    CategoryId: categoryId ?? existing.CategoryId,
                    ParentItemId: existing.ParentItemId,
                    Description: description ?? existing.Description,
                    Aliases: existing.Aliases,
                    Tags: tags ?? existing.Tags,
                    Status: existing.Status,
                    Condition: condition ?? existing.Condition,
                    Brand: brand ?? existing.Brand,
                    ModelNumber: modelNumber ?? existing.ModelNumber,
                    SerialNumber: serialNumber ?? existing.SerialNumber,
                    CurrentQuantity: currentQuantity ?? existing.CurrentQuantity,
                    Unit: unit ?? existing.Unit,
                    MinQuantity: minQuantity ?? existing.MinQuantity,
                    PurchaseDate: existing.PurchaseDate,
                    Retailer: retailer ?? existing.Retailer,
                    PurchasePrice: existing.PurchasePrice,
                    EstimatedReplacementValue: existing.EstimatedReplacementValue,
                    ReturnWindowEndDate: existing.ReturnWindowEndDate,
                    WarrantyExpirationDate: existing.WarrantyExpirationDate,
                    WarrantyNotes: existing.WarrantyNotes,
                    IsPrivate: isPrivate ?? existing.IsPrivate,
                    AttributeValues: existing
                        .AttributeValues.Select(a => new UpsertItemAttributeValueRequest(
                            a.AttributeTemplateId,
                            a.AttributeName,
                            a.FieldType,
                            a.Unit,
                            a.Value
                        ))
                        .ToList(),
                    BarcodeNumber: barcodeNumber ?? existing.BarcodeNumber,
                    SharedWithUserIds: existing.SharedWithUserIds
                );

                return await itemService.UpdateItemAsync(
                        CurrentUserId,
                        itemId,
                        request,
                        cancellationToken
                    ) ?? throw new NotFoundException($"Inventory item '{itemId}' was not found.");
            }
        );
    }

    [McpServerTool(
        Name = "adjust_item_quantity",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Adjust an item's quantity by relative delta (e.g. -2 or +5) or set an absolute quantity."
    )]
    public Task<CallToolResult> AdjustItemQuantityAsync(
        [Description("Inventory item ID (Guid)")] Guid itemId,
        [Description("Relative quantity change (e.g. -1 or 5)")] decimal? delta = null,
        [Description("Absolute quantity override (if delta is omitted)")]
            decimal? absoluteQuantity = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                if (!delta.HasValue && !absoluteQuantity.HasValue)
                {
                    throw new DomainValidationException(
                        "Either delta or absoluteQuantity must be provided.",
                        "Invalid quantity adjustment"
                    );
                }

                return await itemService.AdjustItemQuantityAsync(
                        CurrentUserId,
                        itemId,
                        new AdjustItemQuantityRequest(delta, absoluteQuantity),
                        cancellationToken
                    ) ?? throw new NotFoundException($"Inventory item '{itemId}' was not found.");
            }
        );
    }

    [McpServerTool(
        Name = "batch_create_items",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Batch-create up to 100 inventory items at once, optionally sharing a default location and category."
    )]
    public Task<CallToolResult> BatchCreateItemsAsync(
        [Description("List of rapid intake items to create")]
            IReadOnlyList<RapidIntakeItemRequest> items,
        [Description("Default home location ID (Guid) for items without their own location")]
            Guid? defaultHomeLocationId = null,
        [Description("Default category ID (Guid)")] Guid? defaultCategoryId = null,
        [Description("Whether created items default to private")] bool defaultIsPrivate = false,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await rapidIntakeService.CreateRapidBatchAsync(
                    CurrentUserId,
                    new RapidBatchIntakeRequest(
                        DefaultHomeLocationId: defaultHomeLocationId,
                        DefaultCategoryId: defaultCategoryId,
                        DefaultIsPrivate: defaultIsPrivate,
                        Items: items
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "search_inventory",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Run a smart search across locations, active items, archived items, attributes, and extracted PDF text."
    )]
    public Task<CallToolResult> SearchInventoryAsync(
        [Description("Search query text, short code, brand, or attribute value")]
            string? query = null,
        [Description("Optional location or container filter ID")] Guid? locationId = null,
        [Description("Optional category filter ID")] Guid? categoryId = null,
        [Description("Optional item type filter")] ItemType? itemType = null,
        [Description("Optional item status filter")] ItemStatus? status = null,
        [Description("Set true to return only checked-out or loaned items")]
            bool outOfPlaceOnly = false,
        [Description("Set true to return only low-stock items")] bool lowStockOnly = false,
        [Description("Optional custom attribute name filter")] string? attributeName = null,
        [Description("Optional custom attribute value filter")] string? attributeValue = null,
        [Description("Include archived items in results (default true)")]
            bool includeArchived = true,
        [Description("Search inside extracted PDF/receipt attachment text (default true)")]
            bool includeAttachmentText = true,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await searchService.SearchAsync(
                    CurrentUserId,
                    new SmartSearchQuery(
                        Query: query,
                        LocationId: locationId,
                        CategoryId: categoryId,
                        ItemType: itemType,
                        Status: status,
                        OutOfPlaceOnly: outOfPlaceOnly,
                        LowStockOnly: lowStockOnly,
                        AttributeName: attributeName,
                        AttributeValue: attributeValue,
                        IncludeArchived: includeArchived,
                        IncludeAttachmentText: includeAttachmentText
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "checkout_item",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description("Check out an item for personal use or loan it to an external borrower.")]
    public Task<CallToolResult> CheckoutItemAsync(
        [Description("Inventory item ID (Guid)")] Guid itemId,
        [Description("Set true for external loan to someone outside household")]
            bool isExternalLoan = false,
        [Description("Borrower name (required if isExternalLoan is true)")]
            string? borrowerName = null,
        [Description("Optional borrower contact email/phone")] string? borrowerContact = null,
        [Description("Optional project note or checkout reason")] string? projectOrNote = null,
        [Description("Optional expected return UTC timestamp")]
            DateTimeOffset? expectedReturnAt = null,
        [Description("Optional quantity checked out for Quantity items")] decimal? quantity = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await checkoutService.CheckoutItemAsync(
                    CurrentUserId,
                    itemId,
                    new CheckoutItemRequest(
                        IsExternalLoan: isExternalLoan,
                        BorrowerName: borrowerName,
                        BorrowerContact: borrowerContact,
                        ProjectOrNote: projectOrNote,
                        ExpectedReturnAt: expectedReturnAt,
                        Quantity: quantity
                    ),
                    cancellationToken
                ) ?? throw new NotFoundException($"Inventory item '{itemId}' was not found.")
        );
    }

    [McpServerTool(
        Name = "return_item",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description("Return a checked-out or loaned inventory item back to its home location.")]
    public Task<CallToolResult> ReturnItemAsync(
        [Description("Inventory item ID (Guid)")] Guid itemId,
        [Description("Optional return note")] string? returnNote = null,
        [Description("Optional quantity consumed (subtracted for Quantity items)")]
            decimal? quantityUsed = null,
        [Description("Optional updated item condition on return")]
            ItemCondition? updatedCondition = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await checkoutService.ReturnItemAsync(
                    CurrentUserId,
                    itemId,
                    new ReturnItemRequest(
                        ReturnNote: returnNote,
                        QuantityUsed: quantityUsed,
                        UpdatedCondition: updatedCondition
                    ),
                    cancellationToken
                ) ?? throw new NotFoundException($"Inventory item '{itemId}' was not found.")
        );
    }

    [McpServerTool(
        Name = "list_loadouts",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("List reusable loadout / packing checklists and active loadout checkouts.")]
    public Task<CallToolResult> ListLoadoutsAsync(
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () => await loadoutService.GetLoadoutsAsync(CurrentUserId, cancellationToken)
        );
    }

    [McpServerTool(
        Name = "checkout_loadout",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description("Check out all items in a loadout checklist.")]
    public Task<CallToolResult> CheckoutLoadoutAsync(
        [Description("Loadout ID (Guid)")] Guid loadoutId,
        [Description("Optional checkout project note")] string? checkoutNote = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await loadoutService.CheckoutLoadoutAsync(
                    CurrentUserId,
                    loadoutId,
                    new CheckoutLoadoutRequest(checkoutNote),
                    cancellationToken
                ) ?? throw new NotFoundException($"Loadout '{loadoutId}' was not found.")
        );
    }

    [McpServerTool(
        Name = "return_loadout",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Pack back and return items from an active loadout checkout (defaults to returning all loadout items cleanly)."
    )]
    public Task<CallToolResult> ReturnLoadoutAsync(
        [Description("Loadout ID (Guid)")] Guid loadoutId,
        [Description("Optional per-item return breakdown; omit to return all loadout items")]
            IReadOnlyList<PackBackLoadoutItemEntry>? items = null,
        [Description("Optional pack-back note")] string? returnNote = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                var entries = items;
                if (entries is null || entries.Count == 0)
                {
                    var existing =
                        await loadoutService.GetLoadoutByIdAsync(
                            CurrentUserId,
                            loadoutId,
                            cancellationToken
                        ) ?? throw new NotFoundException($"Loadout '{loadoutId}' was not found.");

                    entries = existing
                        .Items.Select(i => new PackBackLoadoutItemEntry(
                            i.ItemId,
                            IsReturned: true,
                            QuantityUsed: 0m
                        ))
                        .ToList();
                }

                return await loadoutService.PackBackLoadoutAsync(
                        CurrentUserId,
                        loadoutId,
                        new PackBackLoadoutRequest(entries, returnNote),
                        cancellationToken
                    ) ?? throw new NotFoundException($"Loadout '{loadoutId}' was not found.");
            }
        );
    }

    [McpServerTool(
        Name = "get_action_center_overview",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Get the household Upkeep / Action Center overview (overdue loans, maintenance due, low stock, out-of-place, and expiring coverages)."
    )]
    public Task<CallToolResult> GetActionCenterOverviewAsync(
        [Description("Days ahead to inspect expiring warranties and return windows (default 30)")]
            int coverageWindowDays = 30,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await actionCenterService.GetOverviewAsync(
                    CurrentUserId,
                    coverageWindowDays,
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "list_maintenance_schedules",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("List recurring maintenance schedules and recent service logs.")]
    public Task<CallToolResult> ListMaintenanceSchedulesAsync(
        [Description("Optional item ID (Guid) filter")] Guid? itemId = null,
        [Description("Set true to return only overdue or due-soon schedules")] bool dueOnly = false,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await maintenanceService.GetSummaryAsync(
                    CurrentUserId,
                    itemId,
                    dueOnly,
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "complete_maintenance_task",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description("Log completion of a maintenance schedule and compute its next due date.")]
    public Task<CallToolResult> CompleteMaintenanceTaskAsync(
        [Description("Maintenance schedule ID (Guid)")] Guid scheduleId,
        [Description("Optional service notes")] string? notes = null,
        [Description("Optional service cost")] decimal? cost = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await maintenanceService.CompleteTaskAsync(
                    CurrentUserId,
                    scheduleId,
                    new CompleteMaintenanceTaskRequest(Notes: notes, Cost: cost),
                    cancellationToken
                )
                ?? throw new NotFoundException(
                    $"Maintenance schedule '{scheduleId}' was not found."
                )
        );
    }

    [McpServerTool(
        Name = "read_item_attachment_text",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Read bounded extracted text from manuals, receipts, or spec PDFs attached to an item."
    )]
    public Task<CallToolResult> ReadItemAttachmentTextAsync(
        [Description("Inventory item ID (Guid)")] Guid itemId,
        [Description("Optional specific attachment ID (Guid)")] Guid? attachmentId = null,
        [Description("Max characters per attachment (200..16000, default 8000)")]
            int maxCharsPerAttachment = 8000,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                var attachments =
                    await attachmentService.GetAttachmentsAsync(
                        CurrentUserId,
                        itemId,
                        cancellationToken
                    ) ?? throw new NotFoundException($"Inventory item '{itemId}' was not found.");

                var maxChars = Math.Clamp(maxCharsPerAttachment, 200, 16000);
                var filtered = attachments
                    .Where(a => !attachmentId.HasValue || a.Id == attachmentId.Value)
                    .Select(a => new
                    {
                        a.Id,
                        a.FileName,
                        a.AttachmentType,
                        a.ContentType,
                        a.HasExtractedText,
                        ExtractedText = string.IsNullOrEmpty(a.ExtractedText)
                            ? null
                            : (
                                a.ExtractedText.Length > maxChars
                                    ? a.ExtractedText[..maxChars]
                                    : a.ExtractedText
                            ),
                        WasTruncated = a.ExtractedText is not null
                            && a.ExtractedText.Length > maxChars,
                    })
                    .ToList();

                return new
                {
                    itemId,
                    count = filtered.Count,
                    attachments = filtered,
                };
            }
        );
    }

    [McpServerTool(
        Name = "stage_or_archive_item",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Stage an item for declutter (stage_sell / stage_donate), unstage it, or archive it to the graveyard."
    )]
    public Task<CallToolResult> StageOrArchiveItemAsync(
        [Description("Inventory item ID (Guid)")] Guid itemId,
        [Description("Action: 'stage_sell', 'stage_donate', 'unstage', or 'archive'")]
            string action,
        [Description("Optional target resale price when staging to sell")]
            decimal? targetPrice = null,
        [Description("Optional listing note or disposition note")] string? note = null,
        [Description("Required disposition reason when action is 'archive'")]
            DispositionReason? dispositionReason = null,
        [Description("Optional sale proceeds when archiving as Sold")] decimal? salePrice = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                var normalized = (action ?? string.Empty).Trim().ToLowerInvariant();
                ItemDto? result = normalized switch
                {
                    "stage_sell" => await lifecycleService.StageItemAsync(
                        CurrentUserId,
                        itemId,
                        new StageItemRequest(
                            IsToSell: true,
                            TargetPrice: targetPrice,
                            ListingNotes: note
                        ),
                        cancellationToken
                    ),
                    "stage_donate" => await lifecycleService.StageItemAsync(
                        CurrentUserId,
                        itemId,
                        new StageItemRequest(
                            IsToSell: false,
                            TargetPrice: null,
                            ListingNotes: note
                        ),
                        cancellationToken
                    ),
                    "unstage" => await lifecycleService.UnstageItemAsync(
                        CurrentUserId,
                        itemId,
                        cancellationToken
                    ),
                    "archive" => await lifecycleService.ArchiveItemAsync(
                        CurrentUserId,
                        itemId,
                        new ArchiveItemRequest(
                            DispositionReason: dispositionReason ?? DispositionReason.Recycled,
                            DispositionNote: note,
                            SalePrice: salePrice
                        ),
                        cancellationToken
                    ),
                    _ => throw new DomainValidationException(
                        $"Unsupported action '{action}'. Use 'stage_sell', 'stage_donate', 'unstage', or 'archive'.",
                        "Invalid lifecycle action"
                    ),
                };

                return result
                    ?? throw new NotFoundException($"Inventory item '{itemId}' was not found.");
            }
        );
    }

    [McpServerTool(
        Name = "restore_archived_item",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("Restore an archived item from the graveyard back into active inventory.")]
    public Task<CallToolResult> RestoreArchivedItemAsync(
        [Description("Inventory item ID (Guid)")] Guid itemId,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await lifecycleService.RestoreArchivedItemAsync(
                    CurrentUserId,
                    itemId,
                    cancellationToken
                ) ?? throw new NotFoundException($"Inventory item '{itemId}' was not found.")
        );
    }
}
