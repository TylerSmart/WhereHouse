using System.ComponentModel.DataAnnotations;

namespace App.Core.Notifications;

public enum NotificationType
{
    General = 0,
    OverdueLoan = 1,
    MaintenanceDue = 2,
    CoverageExpiring = 3,
    LowStock = 4,
    HouseholdDigest = 5,
}

public sealed record UserNotificationDto(
    Guid Id,
    NotificationType Type,
    string Title,
    string Body,
    string? ActionUrl,
    bool IsRead,
    DateTimeOffset? ReadAt,
    DateTimeOffset CreatedAt
);

public sealed record NotificationFeedDto(int UnreadCount, IReadOnlyList<UserNotificationDto> Items);

public sealed record UserNotificationPreferenceDto(
    bool NotifyOnOverdueLoans,
    bool NotifyOnMaintenanceDue,
    bool NotifyOnExpiringCoverages,
    bool NotifyOnLowStock,
    bool NotifyOnDigests,
    bool EnableWebPush,
    int? QuietHoursStartUtc,
    int? QuietHoursEndUtc,
    string? TimeZoneId = null
);

public sealed record UpdateNotificationPreferencesRequest(
    bool NotifyOnOverdueLoans = true,
    bool NotifyOnMaintenanceDue = true,
    bool NotifyOnExpiringCoverages = true,
    bool NotifyOnLowStock = true,
    bool NotifyOnDigests = true,
    bool EnableWebPush = true,
    [Range(0, 23)] int? QuietHoursStartUtc = null,
    [Range(0, 23)] int? QuietHoursEndUtc = null,
    [MaxLength(100)] string? TimeZoneId = null
);

public sealed record SyncTimeZoneRequest([Required, MaxLength(100)] string TimeZoneId);

public sealed record CreateNotificationInput(
    Guid UserId,
    NotificationType Type,
    string Title,
    string Body,
    string? ActionUrl = null,
    string? DeduplicationKey = null,
    bool BridgeToWebPush = true
);

public sealed record BroadcastNotificationInput(
    NotificationType Type,
    string Title,
    string Body,
    string? ActionUrl = null,
    string? DeduplicationKey = null,
    bool BridgeToWebPush = true
);
