using System.ComponentModel;
using System.Security.Claims;
using App.Core.Exceptions;
using App.Core.Interfaces;
using App.Core.Items;
using App.Core.Locations;
using App.Core.Search;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace App.API.Mcp;

[McpServerToolType]
public sealed class WhereHouseMcpTools(
    ILocationService locationService,
    IItemService itemService,
    ISearchService searchService,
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
        Name = "search_inventory",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("Run a smart search across locations, active items, and archived items.")]
    public Task<CallToolResult> SearchInventoryAsync(
        [Description("Search query text, short code, brand, or attribute value")] string query,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await searchService.SearchAsync(
                    CurrentUserId,
                    new SmartSearchQuery(Query: query),
                    cancellationToken
                )
        );
    }
}
