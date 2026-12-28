using System.Text.Json;
using App.Data.Entities;

namespace App.Data.Services;

/// <summary>
/// Centralized spatial and privacy access checks across inventory services.
/// </summary>
internal static class ItemAccessHelper
{
    public static bool IsSharedWithUser(string? sharedWithUserIdsJson, Guid userId)
    {
        if (string.IsNullOrWhiteSpace(sharedWithUserIdsJson))
        {
            return false;
        }

        try
        {
            var ids = JsonSerializer.Deserialize<Guid[]>(sharedWithUserIdsJson);
            if (ids is null || ids.Length == 0)
            {
                return false;
            }

            foreach (var id in ids)
            {
                if (id == userId)
                {
                    return true;
                }
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsLocationChainPrivate(
        Guid? locationId,
        IReadOnlyDictionary<Guid, LocationNode> locationMap
    )
    {
        if (!locationId.HasValue || !locationMap.TryGetValue(locationId.Value, out var current))
        {
            return false;
        }

        while (current is not null)
        {
            if (current.IsPrivate)
            {
                return true;
            }

            if (
                !current.ParentId.HasValue
                || !locationMap.TryGetValue(current.ParentId.Value, out var parent)
            )
            {
                break;
            }

            current = parent;
        }

        return false;
    }

    public static bool IsLocationAccessible(
        LocationNode node,
        Guid userId,
        IReadOnlyDictionary<Guid, LocationNode> locationMap
    )
    {
        var current = node;
        while (current is not null)
        {
            if (current.IsPrivate && current.OwnerId != userId)
            {
                return false;
            }

            if (!current.ParentId.HasValue)
            {
                break;
            }

            if (!locationMap.TryGetValue(current.ParentId.Value, out var parent))
            {
                break;
            }

            current = parent;
        }

        return true;
    }

    public static HashSet<Guid> ComputeAccessibleLocationIds(
        IEnumerable<LocationNode> allNodes,
        Guid userId
    )
    {
        var locationMap = allNodes.ToDictionary(n => n.Id);
        var accessible = new HashSet<Guid>();

        foreach (var node in locationMap.Values)
        {
            if (IsLocationAccessible(node, userId, locationMap))
            {
                accessible.Add(node.Id);
            }
        }

        return accessible;
    }

    public static HashSet<Guid> ComputeSubtreeLocationIds(
        IEnumerable<LocationNode> allNodes,
        Guid rootId
    )
    {
        var lookup = allNodes.ToLookup(n => n.ParentId);
        var result = new HashSet<Guid> { rootId };
        var queue = new Queue<Guid>();
        queue.Enqueue(rootId);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var child in lookup[current])
            {
                if (result.Add(child.Id))
                {
                    queue.Enqueue(child.Id);
                }
            }
        }

        return result;
    }

    public static bool IsItemDirectlyAccessible(
        bool isPrivate,
        Guid ownerId,
        string? sharedWithUserIdsJson,
        Guid userId
    )
    {
        if (!isPrivate || ownerId == userId)
        {
            return true;
        }

        return IsSharedWithUser(sharedWithUserIdsJson, userId);
    }

    public static bool IsItemAccessible(
        InventoryItem item,
        Guid userId,
        IReadOnlyDictionary<Guid, LocationNode> locationMap
    )
    {
        if (
            !IsItemDirectlyAccessible(
                item.IsPrivate,
                item.OwnerId,
                item.SharedWithUserIdsJson,
                userId
            )
        )
        {
            return false;
        }

        if (item.HomeLocationId.HasValue)
        {
            if (locationMap.TryGetValue(item.HomeLocationId.Value, out var loc))
            {
                return IsLocationAccessible(loc, userId, locationMap);
            }
        }

        return true;
    }

    public static bool IsItemAccessible(
        InventoryItem item,
        Guid userId,
        IReadOnlySet<Guid> accessibleLocationIds
    )
    {
        if (
            !IsItemDirectlyAccessible(
                item.IsPrivate,
                item.OwnerId,
                item.SharedWithUserIdsJson,
                userId
            )
        )
        {
            return false;
        }

        if (
            item.HomeLocationId.HasValue
            && !accessibleLocationIds.Contains(item.HomeLocationId.Value)
        )
        {
            return false;
        }

        return true;
    }

    public static bool IsItemAccessibleForHouseholdScope(
        bool isPrivate,
        Guid ownerId,
        string? sharedWithUserIdsJson,
        Guid? homeLocationId,
        Guid? userScopeId,
        IReadOnlySet<Guid> accessibleLocationIds
    )
    {
        if (userScopeId.HasValue)
        {
            if (
                !IsItemDirectlyAccessible(
                    isPrivate,
                    ownerId,
                    sharedWithUserIdsJson,
                    userScopeId.Value
                )
            )
            {
                return false;
            }
        }
        else
        {
            // Strict household broadcast scope: strip ALL private items regardless of share lists
            if (isPrivate)
            {
                return false;
            }
        }

        if (homeLocationId.HasValue && !accessibleLocationIds.Contains(homeLocationId.Value))
        {
            return false;
        }

        return true;
    }

    public static bool VerifyLocationChainAccessible(
        Guid? locationId,
        Guid userId,
        IReadOnlyDictionary<Guid, LocationNode> locationMap
    )
    {
        if (!locationId.HasValue)
        {
            return true;
        }

        return !locationMap.TryGetValue(locationId.Value, out var loc)
            || IsLocationAccessible(loc, userId, locationMap);
    }
}
