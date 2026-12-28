using App.Core.ActionCenter;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class WebhookEventService(
    AppDbContext dbContext,
    INotificationDispatcher notificationDispatcher
) : IWebhookEventService
{
    public async Task EmitEventAsync(
        InventoryEventPayload payload,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(payload);

        var enabledChannels = await dbContext
            .NotificationChannels.Where(c =>
                c.IsEnabled && (c.OwnerId == payload.ActorUserId || c.IsSharedHouseholdChannel)
            )
            .ToListAsync(cancellationToken);

        var targets = enabledChannels.Where(c => IsChannelEligible(c, payload)).ToList();

        if (targets.Count == 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;

        foreach (var channel in targets)
        {
            NotificationTransportOutcome outcome;
            try
            {
                var command = new NotificationDispatchCommand(
                    channel.ChannelType,
                    channel.Name,
                    channel.EndpointUrl,
                    channel.AccessTokenOrKey,
                    channel.RecipientOrUserKey,
                    channel.SmtpHost,
                    channel.SmtpPort,
                    channel.SmtpUsername,
                    channel.SmtpFromAddress,
                    channel.SmtpUseSsl,
                    payload.Subject,
                    payload.MessageBody,
                    EventName: payload.EventName,
                    EventData: payload.Metadata
                );

                outcome = await notificationDispatcher.DispatchAsync(command, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                outcome = new NotificationTransportOutcome(false, $"Dispatch error: {ex.Message}");
            }

            channel.LastTriggeredAt = now;
            channel.LastDeliveryStatus = outcome.ResponseSummary;

            dbContext.NotificationDeliveryLogs.Add(
                new NotificationDeliveryLog
                {
                    ChannelId = channel.Id,
                    OwnerId = channel.OwnerId,
                    ChannelName = channel.Name,
                    ChannelType = channel.ChannelType,
                    EventType = payload.EventType,
                    Subject = payload.Subject,
                    MessageBody = payload.MessageBody,
                    Success = outcome.Success,
                    ResponseSummary = outcome.ResponseSummary,
                    DeliveredAt = now,
                }
            );
        }

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Delivery logging is best-effort and must not fail primary inventory mutations.
        }
    }

    private static bool IsChannelEligible(
        NotificationChannel channel,
        InventoryEventPayload payload
    )
    {
        // Privacy boundary: private items or items inside private locations never cross shared channels.
        if (payload.IsPrivateItem && channel.IsSharedHouseholdChannel)
        {
            return false;
        }

        if (
            !payload.IsPrivateItem
            && channel.OwnerId != payload.ActorUserId
            && !channel.IsSharedHouseholdChannel
        )
        {
            return false;
        }

        if (payload.IsPrivateItem && channel.OwnerId != payload.ActorUserId)
        {
            return false;
        }

        return payload.EventType switch
        {
            NotificationEventType.LowStockAlert => channel.NotifyOnLowStock
                || channel.ChannelType == NotificationChannelType.GenericWebhook,
            NotificationEventType.MaintenanceCompleted => channel.NotifyOnMaintenanceDue
                || channel.ChannelType == NotificationChannelType.GenericWebhook,
            NotificationEventType.ItemCheckedOut or NotificationEventType.ItemReturned =>
                channel.ChannelType == NotificationChannelType.GenericWebhook,
            _ => channel.ChannelType == NotificationChannelType.GenericWebhook,
        };
    }
}
