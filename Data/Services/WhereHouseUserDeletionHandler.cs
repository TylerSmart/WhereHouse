using App.Core.Authentication;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

/// <summary>
/// Reassigns restrict-deleted user references in WhereHouse to the acting administrator before account removal.
/// </summary>
public sealed class WhereHouseUserDeletionHandler(AppDbContext dbContext) : IUserDeletionHandler
{
    public async Task PrepareForUserDeletionAsync(
        Guid actorAdminUserId,
        Guid targetUserId,
        CancellationToken cancellationToken = default
    )
    {
        var locationNodes = await dbContext
            .LocationNodes.Where(n => n.OwnerId == targetUserId)
            .ToListAsync(cancellationToken);
        foreach (var node in locationNodes)
        {
            node.OwnerId = actorAdminUserId;
        }

        var inventoryItems = await dbContext
            .InventoryItems.Where(i => i.OwnerId == targetUserId)
            .ToListAsync(cancellationToken);
        foreach (var item in inventoryItems)
        {
            item.OwnerId = actorAdminUserId;
        }

        var loadouts = await dbContext
            .Loadouts.Where(l => l.OwnerId == targetUserId)
            .ToListAsync(cancellationToken);
        foreach (var loadout in loadouts)
        {
            loadout.OwnerId = actorAdminUserId;
        }

        var attachments = await dbContext
            .ItemAttachments.Where(a => a.UploadedByUserId == targetUserId)
            .ToListAsync(cancellationToken);
        foreach (var attachment in attachments)
        {
            attachment.UploadedByUserId = actorAdminUserId;
        }

        var createdQrCodes = await dbContext
            .QrCodes.Where(q => q.CreatedByUserId == targetUserId)
            .ToListAsync(cancellationToken);
        foreach (var qrCode in createdQrCodes)
        {
            qrCode.CreatedByUserId = actorAdminUserId;
        }

        var boundQrCodes = await dbContext
            .QrCodes.Where(q => q.BoundByUserId == targetUserId)
            .ToListAsync(cancellationToken);
        foreach (var qrCode in boundQrCodes)
        {
            qrCode.BoundByUserId = actorAdminUserId;
        }
    }
}
