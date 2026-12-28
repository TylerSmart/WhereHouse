namespace App.Core.ActionCenter;

public sealed record InventoryEventPayload(
    string EventName,
    NotificationEventType EventType,
    string Subject,
    string MessageBody,
    Guid ActorUserId,
    bool IsPrivateItem,
    object? Metadata = null
);

public interface IWebhookEventService
{
    Task EmitEventAsync(
        InventoryEventPayload payload,
        CancellationToken cancellationToken = default
    );
}
