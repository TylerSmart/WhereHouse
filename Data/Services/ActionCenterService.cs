using System.Text;
using App.Core.ActionCenter;
using App.Core.Authentication;
using App.Core.Exceptions;
using App.Core.Items;
using App.Core.Maintenance;
using App.Core.Notifications;
using App.Core.Push;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class ActionCenterService(
    AppDbContext dbContext,
    INotificationDispatcher notificationDispatcher,
    IPushNotificationService? pushNotificationService = null,
    INotificationService? notificationService = null
) : IActionCenterService
{
    public async Task<ActionCenterOverviewDto> GetOverviewAsync(
        Guid userId,
        int coverageWindowDays = 30,
        CancellationToken cancellationToken = default
    )
    {
        coverageWindowDays = Math.Clamp(coverageWindowDays, 1, 365);
        var utcNow = DateTimeOffset.UtcNow;
        var coverageMinDate = utcNow.AddDays(-7);
        var coverageMaxDate = utcNow.AddDays(coverageWindowDays);

        var allLocations = await dbContext
            .LocationNodes.AsNoTracking()
            .ToListAsync(cancellationToken);
        var locationMap = allLocations.ToDictionary(l => l.Id);
        var accessibleLocationIds = ComputeAccessibleLocationIds(allLocations, userId);

        var allItems = await dbContext
            .InventoryItems.AsNoTracking()
            .Include(i => i.Category)
            .Where(i => i.Status != ItemStatus.Archived)
            .ToListAsync(cancellationToken);

        var accessibleItems = allItems
            .Where(i => ItemAccessHelper.IsItemAccessible(i, userId, accessibleLocationIds))
            .ToList();

        // 1. Out of Place items (InUse)
        var outOfPlaceList = accessibleItems
            .Where(i => i.Status == ItemStatus.InUse)
            .OrderBy(i => i.CheckedOutAt ?? i.ModifiedAt)
            .Select(i =>
            {
                var daysOut = i.CheckedOutAt.HasValue
                    ? Math.Max(0, (int)Math.Floor((utcNow - i.CheckedOutAt.Value).TotalDays))
                    : 0;

                return new OutOfPlaceItemAlertDto(
                    i.Id,
                    i.ShortCode,
                    i.Name,
                    i.HomeLocationId?.ToString(),
                    ResolveLocationPath(i.HomeLocationId, locationMap),
                    i.CheckedOutByUserId,
                    i.CheckedOutByUsername,
                    i.CheckoutNote,
                    i.ActiveLoadoutId,
                    i.ActiveLoadoutName,
                    i.CheckedOutAt,
                    daysOut
                );
            })
            .ToList();

        // 2. Active External Loans (LoanedOut)
        var loansList = accessibleItems
            .Where(i => i.Status == ItemStatus.LoanedOut)
            .Select(i =>
            {
                var isOverdue = i.CheckoutDueAt.HasValue && i.CheckoutDueAt.Value < utcNow;
                var daysUntilDue = i.CheckoutDueAt.HasValue
                    ? (int)Math.Ceiling((i.CheckoutDueAt.Value - utcNow).TotalDays)
                    : (int?)null;

                return new ExternalLoanAlertDto(
                    i.Id,
                    i.ShortCode,
                    i.Name,
                    ResolveLocationPath(i.HomeLocationId, locationMap),
                    i.CheckedOutToBorrower,
                    i.CheckedOutBorrowerContact,
                    i.CheckoutNote,
                    i.CheckedOutAt,
                    i.CheckoutDueAt,
                    isOverdue,
                    daysUntilDue
                );
            })
            .OrderByDescending(l => l.IsOverdue)
            .ThenBy(l => l.DueAt ?? DateTimeOffset.MaxValue)
            .ToList();

        // 3. Maintenance Due (Overdue or DueSoon)
        var allSchedules = await dbContext
            .MaintenanceSchedules.AsNoTracking()
            .Include(s => s.Item)
            .Where(s => s.IsActive && s.Item.Status != ItemStatus.Archived)
            .ToListAsync(cancellationToken);

        var accessibleSchedules = allSchedules
            .Where(s => ItemAccessHelper.IsItemAccessible(s.Item, userId, accessibleLocationIds))
            .ToList();

        var dueMaintenanceList = new List<MaintenanceScheduleDto>();
        foreach (var s in accessibleSchedules)
        {
            var dueStatus = CalculateDueStatus(s.NextDueAt, utcNow, s.IsActive);
            if (dueStatus is MaintenanceDueStatus.Overdue or MaintenanceDueStatus.DueSoon)
            {
                var daysUntil = (int)Math.Ceiling((s.NextDueAt - utcNow).TotalDays);
                dueMaintenanceList.Add(
                    new MaintenanceScheduleDto(
                        s.Id,
                        s.ItemId,
                        s.Item.ShortCode,
                        s.Item.Name,
                        ResolveLocationPath(s.Item.HomeLocationId, locationMap),
                        s.Title,
                        s.Description,
                        s.IntervalValue,
                        s.IntervalUnit,
                        s.LastCompletedAt,
                        s.NextDueAt,
                        s.IsActive,
                        dueStatus,
                        daysUntil,
                        s.CreatedAt,
                        s.ModifiedAt
                    )
                );
            }
        }

        dueMaintenanceList = dueMaintenanceList
            .OrderByDescending(s => s.DueStatus == MaintenanceDueStatus.Overdue)
            .ThenBy(s => s.NextDueAt)
            .ToList();

        // 4. Expiring Warranties & Return Windows
        var coverageList = new List<ExpiringCoverageAlertDto>();
        foreach (var i in accessibleItems)
        {
            var locationPath = ResolveLocationPath(i.HomeLocationId, locationMap);

            if (
                i.ReturnWindowEndDate.HasValue
                && !i.ReturnWindowAlertDismissedAt.HasValue
                && i.ReturnWindowEndDate.Value >= coverageMinDate
                && i.ReturnWindowEndDate.Value <= coverageMaxDate
            )
            {
                var isExpired = i.ReturnWindowEndDate.Value < utcNow;
                var daysRemaining = (int)
                    Math.Ceiling((i.ReturnWindowEndDate.Value - utcNow).TotalDays);

                coverageList.Add(
                    new ExpiringCoverageAlertDto(
                        i.Id,
                        i.ShortCode,
                        i.Name,
                        i.Brand,
                        i.ModelNumber,
                        i.Retailer,
                        i.PurchasePrice,
                        locationPath,
                        WarrantyOrReturnAlertType.ReturnWindow,
                        i.ReturnWindowEndDate.Value,
                        daysRemaining,
                        isExpired,
                        i.WarrantyNotes
                    )
                );
            }

            if (
                i.WarrantyExpirationDate.HasValue
                && !i.WarrantyAlertDismissedAt.HasValue
                && i.WarrantyExpirationDate.Value >= coverageMinDate
                && i.WarrantyExpirationDate.Value <= coverageMaxDate
            )
            {
                var isExpired = i.WarrantyExpirationDate.Value < utcNow;
                var daysRemaining = (int)
                    Math.Ceiling((i.WarrantyExpirationDate.Value - utcNow).TotalDays);

                coverageList.Add(
                    new ExpiringCoverageAlertDto(
                        i.Id,
                        i.ShortCode,
                        i.Name,
                        i.Brand,
                        i.ModelNumber,
                        i.Retailer,
                        i.PurchasePrice,
                        locationPath,
                        WarrantyOrReturnAlertType.WarrantyExpiration,
                        i.WarrantyExpirationDate.Value,
                        daysRemaining,
                        isExpired,
                        i.WarrantyNotes
                    )
                );
            }
        }

        coverageList = coverageList.OrderBy(c => c.ExpirationDate).ToList();

        // 5. Low Stock Items
        var lowStockList = accessibleItems
            .Where(i => i.MinQuantity.HasValue && i.CurrentQuantity <= i.MinQuantity.Value)
            .Select(i => new LowStockItemAlertDto(
                i.Id,
                i.ShortCode,
                i.Name,
                i.Category?.Name,
                ResolveLocationPath(i.HomeLocationId, locationMap),
                i.CurrentQuantity,
                i.MinQuantity!.Value,
                i.Unit,
                i.Retailer
            ))
            .OrderBy(i => i.CurrentQuantity / Math.Max(1m, i.MinQuantity))
            .ThenBy(i => i.Name)
            .ToList();

        var outOfPlaceCount = outOfPlaceList.Count;
        var activeLoansCount = loansList.Count;
        var overdueLoansCount = loansList.Count(l => l.IsOverdue);
        var maintenanceDueCount = dueMaintenanceList.Count;
        var maintenanceOverdueCount = dueMaintenanceList.Count(s =>
            s.DueStatus == MaintenanceDueStatus.Overdue
        );
        var expiringCoverageCount = coverageList.Count;
        var lowStockCount = lowStockList.Count;
        var totalAlertsCount =
            outOfPlaceCount
            + activeLoansCount
            + maintenanceDueCount
            + expiringCoverageCount
            + lowStockCount;

        return new ActionCenterOverviewDto(
            totalAlertsCount,
            outOfPlaceCount,
            activeLoansCount,
            overdueLoansCount,
            maintenanceDueCount,
            maintenanceOverdueCount,
            expiringCoverageCount,
            lowStockCount,
            outOfPlaceList,
            loansList,
            dueMaintenanceList,
            coverageList,
            lowStockList
        );
    }

    public async Task<bool> DismissCoverageAlertAsync(
        Guid userId,
        Guid itemId,
        WarrantyOrReturnAlertType alertType,
        CancellationToken cancellationToken = default
    )
    {
        if (
            alertType
            is not (
                WarrantyOrReturnAlertType.ReturnWindow
                or WarrantyOrReturnAlertType.WarrantyExpiration
            )
        )
        {
            throw new ArgumentException("Unsupported coverage alert type.", nameof(alertType));
        }

        var item = await dbContext.InventoryItems.FirstOrDefaultAsync(
            i => i.Id == itemId,
            cancellationToken
        );
        if (item is null)
        {
            return false;
        }

        var allLocations = await dbContext
            .LocationNodes.AsNoTracking()
            .ToListAsync(cancellationToken);
        var accessibleLocationIds = ComputeAccessibleLocationIds(allLocations, userId);

        if (!ItemAccessHelper.IsItemAccessible(item, userId, accessibleLocationIds))
        {
            throw new ForbiddenException("You do not have permission to dismiss this alert.");
        }

        var now = DateTimeOffset.UtcNow;
        if (alertType == WarrantyOrReturnAlertType.ReturnWindow)
        {
            item.ReturnWindowAlertDismissedAt = now;
        }
        else
        {
            item.WarrantyAlertDismissedAt = now;
        }

        item.ModifiedAt = now;
        item.ModifiedBy = userId.ToString();
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<NotificationChannelDto>> GetChannelsAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var channels = await dbContext
            .NotificationChannels.AsNoTracking()
            .Where(c => c.OwnerId == userId || c.IsSharedHouseholdChannel)
            .OrderBy(c => c.Name)
            .ToListAsync(cancellationToken);

        return channels.Select(MapChannelToDto).ToList();
    }

    public async Task<NotificationChannelDto?> GetChannelByIdAsync(
        Guid userId,
        Guid channelId,
        CancellationToken cancellationToken = default
    )
    {
        var channel = await dbContext
            .NotificationChannels.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == channelId, cancellationToken);

        if (channel is null)
        {
            return null;
        }

        if (channel.OwnerId != userId && !channel.IsSharedHouseholdChannel)
        {
            throw new ForbiddenException(
                "You do not have permission to view this notification channel."
            );
        }

        return MapChannelToDto(channel);
    }

    public async Task<NotificationChannelDto> CreateChannelAsync(
        Guid userId,
        CreateNotificationChannelRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.IsSharedHouseholdChannel && !await IsUserAdminAsync(userId, cancellationToken))
        {
            throw new ForbiddenException(
                "Administrator privileges are required to create shared household notification channels."
            );
        }

        ValidateChannelConfiguration(
            request.Name,
            request.ChannelType,
            request.EndpointUrl,
            request.AccessTokenOrKey,
            request.RecipientOrUserKey,
            request.SmtpHost
        );

        var channel = new NotificationChannel
        {
            OwnerId = userId,
            Name = request.Name.Trim(),
            ChannelType = request.ChannelType,
            IsEnabled = request.IsEnabled,
            IsSharedHouseholdChannel = request.IsSharedHouseholdChannel,
            EndpointUrl = string.IsNullOrWhiteSpace(request.EndpointUrl)
                ? null
                : request.EndpointUrl.Trim(),
            AccessTokenOrKey = string.IsNullOrWhiteSpace(request.AccessTokenOrKey)
                ? null
                : request.AccessTokenOrKey.Trim(),
            RecipientOrUserKey = string.IsNullOrWhiteSpace(request.RecipientOrUserKey)
                ? null
                : request.RecipientOrUserKey.Trim(),
            SmtpHost = string.IsNullOrWhiteSpace(request.SmtpHost) ? null : request.SmtpHost.Trim(),
            SmtpPort = request.SmtpPort,
            SmtpUsername = string.IsNullOrWhiteSpace(request.SmtpUsername)
                ? null
                : request.SmtpUsername.Trim(),
            SmtpFromAddress = string.IsNullOrWhiteSpace(request.SmtpFromAddress)
                ? null
                : request.SmtpFromAddress.Trim(),
            SmtpUseSsl = request.SmtpUseSsl,
            NotifyOnOverdueLoans = request.NotifyOnOverdueLoans,
            NotifyOnMaintenanceDue = request.NotifyOnMaintenanceDue,
            NotifyOnExpiringWarranties = request.NotifyOnExpiringWarranties,
            NotifyOnLowStock = request.NotifyOnLowStock,
            EnableWeeklyDigest = request.EnableWeeklyDigest,
            DigestDayOfWeek = request.DigestDayOfWeek,
            DigestHourUtc = Math.Clamp(request.DigestHourUtc, 0, 23),
        };

        dbContext.NotificationChannels.Add(channel);
        await dbContext.SaveChangesAsync(cancellationToken);

        return MapChannelToDto(channel);
    }

    public async Task<NotificationChannelDto?> UpdateChannelAsync(
        Guid userId,
        Guid channelId,
        UpdateNotificationChannelRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var channel = await dbContext.NotificationChannels.FirstOrDefaultAsync(
            c => c.Id == channelId,
            cancellationToken
        );

        if (channel is null)
        {
            return null;
        }

        var isAdmin = await IsUserAdminAsync(userId, cancellationToken);
        if (channel.IsSharedHouseholdChannel ? !isAdmin : channel.OwnerId != userId)
        {
            throw new ForbiddenException(
                "You do not have permission to modify this notification channel."
            );
        }

        if (request.IsSharedHouseholdChannel && !channel.IsSharedHouseholdChannel && !isAdmin)
        {
            throw new ForbiddenException(
                "Administrator privileges are required to configure shared household notification channels."
            );
        }

        var effectiveTokenOrKey = request.ClearAccessTokenOrKey
            ? null
            : (
                !string.IsNullOrWhiteSpace(request.AccessTokenOrKey)
                    ? request.AccessTokenOrKey
                    : channel.AccessTokenOrKey
            );

        ValidateChannelConfiguration(
            request.Name,
            request.ChannelType,
            request.EndpointUrl,
            effectiveTokenOrKey,
            request.RecipientOrUserKey,
            request.SmtpHost
        );

        channel.Name = request.Name.Trim();
        channel.ChannelType = request.ChannelType;
        channel.IsEnabled = request.IsEnabled;
        channel.IsSharedHouseholdChannel = request.IsSharedHouseholdChannel;
        channel.EndpointUrl = string.IsNullOrWhiteSpace(request.EndpointUrl)
            ? null
            : request.EndpointUrl.Trim();
        channel.RecipientOrUserKey = string.IsNullOrWhiteSpace(request.RecipientOrUserKey)
            ? null
            : request.RecipientOrUserKey.Trim();
        channel.SmtpHost = string.IsNullOrWhiteSpace(request.SmtpHost)
            ? null
            : request.SmtpHost.Trim();
        channel.SmtpPort = request.SmtpPort;
        channel.SmtpUsername = string.IsNullOrWhiteSpace(request.SmtpUsername)
            ? null
            : request.SmtpUsername.Trim();
        channel.SmtpFromAddress = string.IsNullOrWhiteSpace(request.SmtpFromAddress)
            ? null
            : request.SmtpFromAddress.Trim();
        channel.SmtpUseSsl = request.SmtpUseSsl;
        channel.NotifyOnOverdueLoans = request.NotifyOnOverdueLoans;
        channel.NotifyOnMaintenanceDue = request.NotifyOnMaintenanceDue;
        channel.NotifyOnExpiringWarranties = request.NotifyOnExpiringWarranties;
        channel.NotifyOnLowStock = request.NotifyOnLowStock;
        channel.EnableWeeklyDigest = request.EnableWeeklyDigest;
        channel.DigestDayOfWeek = request.DigestDayOfWeek;
        channel.DigestHourUtc = Math.Clamp(request.DigestHourUtc, 0, 23);

        if (request.ClearAccessTokenOrKey)
        {
            channel.AccessTokenOrKey = null;
        }
        else if (!string.IsNullOrWhiteSpace(request.AccessTokenOrKey))
        {
            channel.AccessTokenOrKey = request.AccessTokenOrKey.Trim();
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return MapChannelToDto(channel);
    }

    public async Task<bool> DeleteChannelAsync(
        Guid userId,
        Guid channelId,
        CancellationToken cancellationToken = default
    )
    {
        var channel = await dbContext.NotificationChannels.FirstOrDefaultAsync(
            c => c.Id == channelId,
            cancellationToken
        );

        if (channel is null)
        {
            return false;
        }

        var isAdmin = await IsUserAdminAsync(userId, cancellationToken);
        if (channel.IsSharedHouseholdChannel ? !isAdmin : channel.OwnerId != userId)
        {
            throw new ForbiddenException(
                "You do not have permission to delete this notification channel."
            );
        }

        dbContext.NotificationChannels.Remove(channel);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<NotificationDeliveryLogDto?> SendTestNotificationAsync(
        Guid userId,
        Guid channelId,
        CancellationToken cancellationToken = default
    )
    {
        var channel = await dbContext.NotificationChannels.FirstOrDefaultAsync(
            c => c.Id == channelId,
            cancellationToken
        );

        if (channel is null)
        {
            return null;
        }

        if (channel.OwnerId != userId && !channel.IsSharedHouseholdChannel)
        {
            throw new ForbiddenException(
                "You do not have permission to trigger tests for this notification channel."
            );
        }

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
            "WhereHouse — Test Notification",
            $"This is a test notification from your WhereHouse Action Center for channel '{channel.Name}'."
        );

        var outcome = await notificationDispatcher.DispatchAsync(command, cancellationToken);
        var now = DateTimeOffset.UtcNow;

        var log = new NotificationDeliveryLog
        {
            ChannelId = channel.Id,
            OwnerId = userId,
            ChannelName = channel.Name,
            ChannelType = channel.ChannelType,
            EventType = NotificationEventType.TestNotification,
            Subject = command.Subject,
            MessageBody = command.MessageBody,
            Success = outcome.Success,
            ResponseSummary = outcome.ResponseSummary,
            DeliveredAt = now,
        };

        channel.LastTriggeredAt = now;
        channel.LastDeliveryStatus = outcome.ResponseSummary;

        dbContext.NotificationDeliveryLogs.Add(log);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new NotificationDeliveryLogDto(
            log.Id,
            log.ChannelId,
            log.ChannelName,
            log.ChannelType,
            log.EventType,
            log.Subject,
            log.MessageBody,
            log.Success,
            log.ResponseSummary,
            log.DeliveredAt
        );
    }

    public async Task<NotificationDispatchResultDto> SendDigestAsync(
        Guid userId,
        SendNotificationDigestRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        List<NotificationChannel> targets;

        if (request.ChannelId.HasValue)
        {
            var single = await dbContext.NotificationChannels.FirstOrDefaultAsync(
                c => c.Id == request.ChannelId.Value,
                cancellationToken
            );

            if (single is null)
            {
                throw new ArgumentException("Notification channel not found.", nameof(request));
            }

            if (single.OwnerId != userId && !single.IsSharedHouseholdChannel)
            {
                throw new ForbiddenException(
                    "You do not have permission to send a digest to this channel."
                );
            }

            targets = [single];
        }
        else
        {
            targets = await dbContext
                .NotificationChannels.Where(c =>
                    c.IsEnabled && (c.OwnerId == userId || c.IsSharedHouseholdChannel)
                )
                .ToListAsync(cancellationToken);
        }

        var now = DateTimeOffset.UtcNow;
        var subject = $"WhereHouse — Household Digest ({now:MMM d, yyyy})";

        if (targets.Count == 0)
        {
            if (!request.ChannelId.HasValue)
            {
                await SendUserDigestNotificationAsync(
                    userId,
                    request.CoverageWindowDays,
                    now,
                    cancellationToken
                );
            }

            return new NotificationDispatchResultDto(
                0,
                0,
                0,
                "No Active Channels",
                "No enabled notification channels targeted.",
                []
            );
        }

        var deliveries = new List<NotificationDeliveryLogDto>();
        var successCount = 0;
        var failureCount = 0;
        string previewBody = string.Empty;

        foreach (var channel in targets)
        {
            // Strict Privacy Rule: shared household channels must NOT leak private items!
            var overview = await GetOverviewInternalAsync(
                channel.IsSharedHouseholdChannel ? null : channel.OwnerId,
                request.CoverageWindowDays,
                cancellationToken
            );

            var body = FormatDigestBody(channel, overview, now);
            if (string.IsNullOrEmpty(previewBody))
            {
                previewBody = body;
            }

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
                subject,
                body
            );

            var outcome = await notificationDispatcher.DispatchAsync(command, cancellationToken);
            if (outcome.Success)
            {
                successCount++;
            }
            else
            {
                failureCount++;
            }

            var log = new NotificationDeliveryLog
            {
                ChannelId = channel.Id,
                OwnerId = userId,
                ChannelName = channel.Name,
                ChannelType = channel.ChannelType,
                EventType = NotificationEventType.WeeklyDigest,
                Subject = subject,
                MessageBody = body,
                Success = outcome.Success,
                ResponseSummary = outcome.ResponseSummary,
                DeliveredAt = now,
            };

            channel.LastTriggeredAt = now;
            channel.LastDeliveryStatus = outcome.ResponseSummary;

            dbContext.NotificationDeliveryLogs.Add(log);
            deliveries.Add(
                new NotificationDeliveryLogDto(
                    log.Id,
                    log.ChannelId,
                    log.ChannelName,
                    log.ChannelType,
                    log.EventType,
                    log.Subject,
                    log.MessageBody,
                    log.Success,
                    log.ResponseSummary,
                    log.DeliveredAt
                )
            );
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        if (!request.ChannelId.HasValue)
        {
            await SendUserDigestNotificationAsync(
                userId,
                request.CoverageWindowDays,
                now,
                cancellationToken
            );
        }

        return new NotificationDispatchResultDto(
            targets.Count,
            successCount,
            failureCount,
            subject,
            previewBody,
            deliveries
        );
    }

    public async Task<NotificationDispatchResultDto> ProcessScheduledNotificationsAsync(
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default
    )
    {
        var allEnabledChannels = await dbContext
            .NotificationChannels.Where(c => c.IsEnabled)
            .ToListAsync(cancellationToken);

        var cooldownCutoff = utcNow.AddHours(-20);
        var eligibleChannels = allEnabledChannels
            .Where(c => !c.LastTriggeredAt.HasValue || c.LastTriggeredAt.Value <= cooldownCutoff)
            .ToList();

        var deliveries = new List<NotificationDeliveryLogDto>();
        var successCount = 0;
        var failureCount = 0;
        var dispatchedCount = 0;
        var previewSubject = string.Empty;
        var previewBody = string.Empty;

        foreach (var channel in eligibleChannels)
        {
            var isWeeklyScheduleMatch =
                channel.EnableWeeklyDigest
                && channel.DigestDayOfWeek == utcNow.DayOfWeek
                && channel.DigestHourUtc == utcNow.Hour;

            var overview = await GetOverviewInternalAsync(
                channel.IsSharedHouseholdChannel ? null : channel.OwnerId,
                30,
                cancellationToken
            );

            NotificationEventType eventType;
            string subject;

            if (isWeeklyScheduleMatch && overview.TotalAlertsCount > 0)
            {
                eventType = NotificationEventType.WeeklyDigest;
                subject = $"WhereHouse — Household Digest ({utcNow:MMM d, yyyy})";
            }
            else if (!isWeeklyScheduleMatch)
            {
                if (channel.NotifyOnOverdueLoans && overview.OverdueLoansCount > 0)
                {
                    eventType = NotificationEventType.OverdueLoanAlert;
                    subject = $"WhereHouse Alert — Overdue Loans ({overview.OverdueLoansCount})";
                }
                else if (channel.NotifyOnMaintenanceDue && overview.MaintenanceDueCount > 0)
                {
                    eventType = NotificationEventType.MaintenanceDueAlert;
                    subject =
                        $"WhereHouse Alert — Maintenance Due ({overview.MaintenanceDueCount})";
                }
                else if (channel.NotifyOnExpiringWarranties && overview.ExpiringCoverageCount > 0)
                {
                    eventType = NotificationEventType.WarrantyReturnExpiryAlert;
                    subject =
                        $"WhereHouse Alert — Expiring Warranties/Returns ({overview.ExpiringCoverageCount})";
                }
                else if (channel.NotifyOnLowStock && overview.LowStockCount > 0)
                {
                    eventType = NotificationEventType.LowStockAlert;
                    subject = $"WhereHouse Alert — Low Stock Items ({overview.LowStockCount})";
                }
                else
                {
                    continue;
                }
            }
            else
            {
                continue;
            }

            var body = FormatDigestBody(channel, overview, utcNow);
            if (string.IsNullOrEmpty(previewSubject))
            {
                previewSubject = subject;
                previewBody = body;
            }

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
                subject,
                body
            );

            var outcome = await notificationDispatcher.DispatchAsync(command, cancellationToken);
            dispatchedCount++;

            if (outcome.Success)
            {
                successCount++;
            }
            else
            {
                failureCount++;
            }

            var log = new NotificationDeliveryLog
            {
                ChannelId = channel.Id,
                OwnerId = channel.OwnerId,
                ChannelName = channel.Name,
                ChannelType = channel.ChannelType,
                EventType = eventType,
                Subject = subject,
                MessageBody = body,
                Success = outcome.Success,
                ResponseSummary = outcome.ResponseSummary,
                DeliveredAt = utcNow,
            };

            channel.LastTriggeredAt = utcNow;
            channel.LastDeliveryStatus = outcome.ResponseSummary;

            dbContext.NotificationDeliveryLogs.Add(log);
            deliveries.Add(
                new NotificationDeliveryLogDto(
                    log.Id,
                    log.ChannelId,
                    log.ChannelName,
                    log.ChannelType,
                    log.EventType,
                    log.Subject,
                    log.MessageBody,
                    log.Success,
                    log.ResponseSummary,
                    log.DeliveredAt
                )
            );
        }

        if (dispatchedCount > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        if (notificationService is not null)
        {
            await EmitScheduledInAppNotificationsAsync(utcNow, cancellationToken);
        }
        else if (pushNotificationService is not null)
        {
            var eligiblePushUserIds = await dbContext
                .PushSubscriptions.AsNoTracking()
                .Where(s =>
                    s.IsEnabled
                    && (!s.LastDeliveredAt.HasValue || s.LastDeliveredAt.Value <= cooldownCutoff)
                )
                .Select(s => s.UserId)
                .Distinct()
                .ToListAsync(cancellationToken);

            foreach (var pushUserId in eligiblePushUserIds)
            {
                await TrySendUserPushDigestAsync(
                    pushUserId,
                    30,
                    $"WhereHouse Alerts ({utcNow:MMM d, yyyy})",
                    "wherehouse-scheduled-alerts",
                    onlyWhenAlertsExist: true,
                    cancellationToken
                );
            }
        }

        return new NotificationDispatchResultDto(
            dispatchedCount,
            successCount,
            failureCount,
            previewSubject,
            previewBody,
            deliveries
        );
    }

    public async Task<IReadOnlyList<NotificationDeliveryLogDto>> GetRecentDeliveriesAsync(
        Guid userId,
        int limit = 30,
        CancellationToken cancellationToken = default
    )
    {
        limit = Math.Clamp(limit, 1, 100);

        var accessibleChannelIds = await dbContext
            .NotificationChannels.AsNoTracking()
            .Where(c => c.OwnerId == userId || c.IsSharedHouseholdChannel)
            .Select(c => c.Id)
            .ToListAsync(cancellationToken);

        var logs = await dbContext
            .NotificationDeliveryLogs.AsNoTracking()
            .Where(l => accessibleChannelIds.Contains(l.ChannelId) || l.OwnerId == userId)
            .OrderByDescending(l => l.DeliveredAt)
            .Take(limit)
            .ToListAsync(cancellationToken);

        return logs.Select(l => new NotificationDeliveryLogDto(
                l.Id,
                l.ChannelId,
                l.ChannelName,
                l.ChannelType,
                l.EventType,
                l.Subject,
                l.MessageBody,
                l.Success,
                l.ResponseSummary,
                l.DeliveredAt
            ))
            .ToList();
    }

    private async Task<ActionCenterOverviewDto> GetOverviewInternalAsync(
        Guid? userScopeId,
        int coverageWindowDays,
        CancellationToken cancellationToken
    )
    {
        coverageWindowDays = Math.Clamp(coverageWindowDays, 1, 365);
        var utcNow = DateTimeOffset.UtcNow;
        var coverageMinDate = utcNow.AddDays(-7);
        var coverageMaxDate = utcNow.AddDays(coverageWindowDays);

        var allLocations = await dbContext
            .LocationNodes.AsNoTracking()
            .ToListAsync(cancellationToken);
        var locationMap = allLocations.ToDictionary(l => l.Id);
        var accessibleLocationIds = ComputeAccessibleLocationIds(allLocations, userScopeId);

        var allItems = await dbContext
            .InventoryItems.AsNoTracking()
            .Include(i => i.Category)
            .Where(i => i.Status != ItemStatus.Archived)
            .ToListAsync(cancellationToken);

        var accessibleItems = allItems
            .Where(i =>
                ItemAccessHelper.IsItemAccessibleForHouseholdScope(
                    i.IsPrivate,
                    i.OwnerId,
                    i.SharedWithUserIdsJson,
                    i.HomeLocationId,
                    userScopeId,
                    accessibleLocationIds
                )
            )
            .ToList();

        var outOfPlaceList = accessibleItems
            .Where(i => i.Status == ItemStatus.InUse)
            .OrderBy(i => i.CheckedOutAt ?? i.ModifiedAt)
            .Select(i =>
            {
                var daysOut = i.CheckedOutAt.HasValue
                    ? Math.Max(0, (int)Math.Floor((utcNow - i.CheckedOutAt.Value).TotalDays))
                    : 0;

                return new OutOfPlaceItemAlertDto(
                    i.Id,
                    i.ShortCode,
                    i.Name,
                    i.HomeLocationId?.ToString(),
                    ResolveLocationPath(i.HomeLocationId, locationMap),
                    i.CheckedOutByUserId,
                    i.CheckedOutByUsername,
                    i.CheckoutNote,
                    i.ActiveLoadoutId,
                    i.ActiveLoadoutName,
                    i.CheckedOutAt,
                    daysOut
                );
            })
            .ToList();

        var loansList = accessibleItems
            .Where(i => i.Status == ItemStatus.LoanedOut)
            .Select(i =>
            {
                var isOverdue = i.CheckoutDueAt.HasValue && i.CheckoutDueAt.Value < utcNow;
                var daysUntilDue = i.CheckoutDueAt.HasValue
                    ? (int)Math.Ceiling((i.CheckoutDueAt.Value - utcNow).TotalDays)
                    : (int?)null;

                return new ExternalLoanAlertDto(
                    i.Id,
                    i.ShortCode,
                    i.Name,
                    ResolveLocationPath(i.HomeLocationId, locationMap),
                    i.CheckedOutToBorrower,
                    i.CheckedOutBorrowerContact,
                    i.CheckoutNote,
                    i.CheckedOutAt,
                    i.CheckoutDueAt,
                    isOverdue,
                    daysUntilDue
                );
            })
            .OrderByDescending(l => l.IsOverdue)
            .ThenBy(l => l.DueAt ?? DateTimeOffset.MaxValue)
            .ToList();

        var allSchedules = await dbContext
            .MaintenanceSchedules.AsNoTracking()
            .Include(s => s.Item)
            .Where(s => s.IsActive && s.Item.Status != ItemStatus.Archived)
            .ToListAsync(cancellationToken);

        var accessibleSchedules = allSchedules
            .Where(s =>
                ItemAccessHelper.IsItemAccessibleForHouseholdScope(
                    s.Item.IsPrivate,
                    s.Item.OwnerId,
                    s.Item.SharedWithUserIdsJson,
                    s.Item.HomeLocationId,
                    userScopeId,
                    accessibleLocationIds
                )
            )
            .ToList();

        var dueMaintenanceList = new List<MaintenanceScheduleDto>();
        foreach (var s in accessibleSchedules)
        {
            var dueStatus = CalculateDueStatus(s.NextDueAt, utcNow, s.IsActive);
            if (dueStatus is MaintenanceDueStatus.Overdue or MaintenanceDueStatus.DueSoon)
            {
                var daysUntil = (int)Math.Ceiling((s.NextDueAt - utcNow).TotalDays);
                dueMaintenanceList.Add(
                    new MaintenanceScheduleDto(
                        s.Id,
                        s.ItemId,
                        s.Item.ShortCode,
                        s.Item.Name,
                        ResolveLocationPath(s.Item.HomeLocationId, locationMap),
                        s.Title,
                        s.Description,
                        s.IntervalValue,
                        s.IntervalUnit,
                        s.LastCompletedAt,
                        s.NextDueAt,
                        s.IsActive,
                        dueStatus,
                        daysUntil,
                        s.CreatedAt,
                        s.ModifiedAt
                    )
                );
            }
        }

        dueMaintenanceList = dueMaintenanceList
            .OrderByDescending(s => s.DueStatus == MaintenanceDueStatus.Overdue)
            .ThenBy(s => s.NextDueAt)
            .ToList();

        var coverageList = new List<ExpiringCoverageAlertDto>();
        foreach (var i in accessibleItems)
        {
            var locationPath = ResolveLocationPath(i.HomeLocationId, locationMap);

            if (
                i.ReturnWindowEndDate.HasValue
                && !i.ReturnWindowAlertDismissedAt.HasValue
                && i.ReturnWindowEndDate.Value >= coverageMinDate
                && i.ReturnWindowEndDate.Value <= coverageMaxDate
            )
            {
                var isExpired = i.ReturnWindowEndDate.Value < utcNow;
                var daysRemaining = (int)
                    Math.Ceiling((i.ReturnWindowEndDate.Value - utcNow).TotalDays);

                coverageList.Add(
                    new ExpiringCoverageAlertDto(
                        i.Id,
                        i.ShortCode,
                        i.Name,
                        i.Brand,
                        i.ModelNumber,
                        i.Retailer,
                        i.PurchasePrice,
                        locationPath,
                        WarrantyOrReturnAlertType.ReturnWindow,
                        i.ReturnWindowEndDate.Value,
                        daysRemaining,
                        isExpired,
                        i.WarrantyNotes
                    )
                );
            }

            if (
                i.WarrantyExpirationDate.HasValue
                && !i.WarrantyAlertDismissedAt.HasValue
                && i.WarrantyExpirationDate.Value >= coverageMinDate
                && i.WarrantyExpirationDate.Value <= coverageMaxDate
            )
            {
                var isExpired = i.WarrantyExpirationDate.Value < utcNow;
                var daysRemaining = (int)
                    Math.Ceiling((i.WarrantyExpirationDate.Value - utcNow).TotalDays);

                coverageList.Add(
                    new ExpiringCoverageAlertDto(
                        i.Id,
                        i.ShortCode,
                        i.Name,
                        i.Brand,
                        i.ModelNumber,
                        i.Retailer,
                        i.PurchasePrice,
                        locationPath,
                        WarrantyOrReturnAlertType.WarrantyExpiration,
                        i.WarrantyExpirationDate.Value,
                        daysRemaining,
                        isExpired,
                        i.WarrantyNotes
                    )
                );
            }
        }

        coverageList = coverageList.OrderBy(c => c.ExpirationDate).ToList();

        var lowStockList = accessibleItems
            .Where(i => i.MinQuantity.HasValue && i.CurrentQuantity <= i.MinQuantity.Value)
            .Select(i => new LowStockItemAlertDto(
                i.Id,
                i.ShortCode,
                i.Name,
                i.Category?.Name,
                ResolveLocationPath(i.HomeLocationId, locationMap),
                i.CurrentQuantity,
                i.MinQuantity!.Value,
                i.Unit,
                i.Retailer
            ))
            .OrderBy(i => i.CurrentQuantity / Math.Max(1m, i.MinQuantity))
            .ThenBy(i => i.Name)
            .ToList();

        var outOfPlaceCount = outOfPlaceList.Count;
        var activeLoansCount = loansList.Count;
        var overdueLoansCount = loansList.Count(l => l.IsOverdue);
        var maintenanceDueCount = dueMaintenanceList.Count;
        var maintenanceOverdueCount = dueMaintenanceList.Count(s =>
            s.DueStatus == MaintenanceDueStatus.Overdue
        );
        var expiringCoverageCount = coverageList.Count;
        var lowStockCount = lowStockList.Count;
        var totalAlertsCount =
            outOfPlaceCount
            + activeLoansCount
            + maintenanceDueCount
            + expiringCoverageCount
            + lowStockCount;

        return new ActionCenterOverviewDto(
            totalAlertsCount,
            outOfPlaceCount,
            activeLoansCount,
            overdueLoansCount,
            maintenanceDueCount,
            maintenanceOverdueCount,
            expiringCoverageCount,
            lowStockCount,
            outOfPlaceList,
            loansList,
            dueMaintenanceList,
            coverageList,
            lowStockList
        );
    }

    private static string FormatDigestBody(
        NotificationChannel channel,
        ActionCenterOverviewDto overview,
        DateTimeOffset timestamp
    )
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# WhereHouse Action Center Digest");
        sb.AppendLine($"Generated: {timestamp:yyyy-MM-dd HH:mm} UTC");
        sb.AppendLine();

        sb.AppendLine($"Summary: {overview.TotalAlertsCount} Total Alerts across your household.");
        sb.AppendLine();

        if (channel.NotifyOnOverdueLoans && overview.ActiveLoansCount > 0)
        {
            sb.AppendLine(
                $"## External Loans ({overview.ActiveLoansCount} Active, {overview.OverdueLoansCount} Overdue)"
            );
            foreach (var loan in overview.ExternalLoans.Take(5))
            {
                var dueStr = loan.DueAt.HasValue
                    ? $"Due: {loan.DueAt.Value:yyyy-MM-dd}"
                    : "No due date";
                var statusStr = loan.IsOverdue ? "**[OVERDUE]** " : string.Empty;
                sb.AppendLine(
                    $"- {statusStr}{loan.ShortCode} {loan.Name} -> {loan.BorrowerName ?? "Borrower"} ({dueStr})"
                );
            }
            if (overview.ExternalLoans.Count > 5)
            {
                sb.AppendLine($"  *(and {overview.ExternalLoans.Count - 5} more loans...)*");
            }
            sb.AppendLine();
        }

        if (channel.NotifyOnMaintenanceDue && overview.MaintenanceDueCount > 0)
        {
            sb.AppendLine(
                $"## Maintenance Due ({overview.MaintenanceDueCount} Tasks, {overview.MaintenanceOverdueCount} Overdue)"
            );
            foreach (var task in overview.DueMaintenanceSchedules.Take(5))
            {
                var statusStr =
                    task.DueStatus == MaintenanceDueStatus.Overdue
                        ? "**[OVERDUE]** "
                        : string.Empty;
                sb.AppendLine(
                    $"- {statusStr}{task.Title} on {task.ItemShortCode} {task.ItemName} (Due: {task.NextDueAt:yyyy-MM-dd})"
                );
            }
            if (overview.DueMaintenanceSchedules.Count > 5)
            {
                sb.AppendLine(
                    $"  *(and {overview.DueMaintenanceSchedules.Count - 5} more maintenance tasks...)*"
                );
            }
            sb.AppendLine();
        }

        if (channel.NotifyOnExpiringWarranties && overview.ExpiringCoverageCount > 0)
        {
            sb.AppendLine($"## Expiring Coverages ({overview.ExpiringCoverageCount} Items)");
            foreach (var cov in overview.ExpiringCoverages.Take(5))
            {
                var typeStr =
                    cov.AlertType == WarrantyOrReturnAlertType.ReturnWindow
                        ? "Return Window"
                        : "Warranty";
                var expiredStr = cov.IsExpired ? "**[EXPIRED]** " : string.Empty;
                sb.AppendLine(
                    $"- {expiredStr}{cov.ShortCode} {cov.Name} ({typeStr} expires {cov.ExpirationDate:yyyy-MM-dd})"
                );
            }
            if (overview.ExpiringCoverages.Count > 5)
            {
                sb.AppendLine(
                    $"  *(and {overview.ExpiringCoverages.Count - 5} more coverage items...)*"
                );
            }
            sb.AppendLine();
        }

        if (channel.NotifyOnLowStock && overview.LowStockCount > 0)
        {
            sb.AppendLine($"## Low Stock Alerts ({overview.LowStockCount} Items)");
            foreach (var item in overview.LowStockItems.Take(5))
            {
                sb.AppendLine(
                    $"- {item.ShortCode} {item.Name}: {item.CurrentQuantity} / {item.MinQuantity} {item.Unit ?? "units"}"
                );
            }
            if (overview.LowStockItems.Count > 5)
            {
                sb.AppendLine(
                    $"  *(and {overview.LowStockItems.Count - 5} more low stock items...)*"
                );
            }
            sb.AppendLine();
        }

        if (overview.OutOfPlaceCount > 0)
        {
            sb.AppendLine($"## Out of Place ({overview.OutOfPlaceCount} Items In Use)");
            foreach (var item in overview.OutOfPlaceItems.Take(5))
            {
                var userStr = !string.IsNullOrWhiteSpace(item.CheckedOutByUsername)
                    ? $"by {item.CheckedOutByUsername}"
                    : string.Empty;
                sb.AppendLine(
                    $"- {item.ShortCode} {item.Name} {userStr} ({item.DaysOut} days out)"
                );
            }
            if (overview.OutOfPlaceItems.Count > 5)
            {
                sb.AppendLine(
                    $"  *(and {overview.OutOfPlaceItems.Count - 5} more out of place items...)*"
                );
            }
            sb.AppendLine();
        }

        return sb.ToString().TrimEnd();
    }

    private async Task SendUserDigestNotificationAsync(
        Guid userId,
        int coverageWindowDays,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken
    )
    {
        if (notificationService is null)
        {
            await TrySendUserPushDigestAsync(
                userId,
                coverageWindowDays,
                $"WhereHouse — Your Digest ({utcNow:MMM d, yyyy})",
                "wherehouse-digest",
                onlyWhenAlertsExist: false,
                cancellationToken
            );
            return;
        }

        var overview = await GetOverviewInternalAsync(
            userId,
            coverageWindowDays,
            cancellationToken
        );
        await notificationService.NotifyAsync(
            new CreateNotificationInput(
                userId,
                NotificationType.HouseholdDigest,
                $"WhereHouse — Your Digest ({utcNow:MMM d, yyyy})",
                FormatInAppDigestBody(overview),
                ActionUrl: "/action-center",
                DeduplicationKey: null,
                BridgeToWebPush: true
            ),
            cancellationToken
        );
    }

    private async Task EmitScheduledInAppNotificationsAsync(
        DateTimeOffset utcNow,
        CancellationToken cancellationToken
    )
    {
        var userPrefsById = await dbContext
            .UserNotificationPreferences.AsNoTracking()
            .ToDictionaryAsync(p => p.UserId, cancellationToken);

        var userIds = await dbContext
            .Users.AsNoTracking()
            .Select(u => u.Id)
            .ToListAsync(cancellationToken);

        foreach (var userId in userIds)
        {
            userPrefsById.TryGetValue(userId, out var prefs);
            var localDate = ResolveLocalDate(utcNow, prefs?.TimeZoneId);
            var overview = await GetOverviewInternalAsync(userId, 30, cancellationToken);

            var categoryAlerts = new (
                int Count,
                NotificationType Type,
                string KeyPrefix,
                string Title,
                string Body,
                string ActionUrl
            )[]
            {
                (
                    overview.OverdueLoansCount,
                    NotificationType.OverdueLoan,
                    "overdue-loans",
                    overview.OverdueLoansCount == 1
                        ? "1 overdue loan"
                        : $"{overview.OverdueLoansCount} overdue loans",
                    FormatItemList(
                        overview.ExternalLoans.Where(l => l.IsOverdue).Select(l => l.Name),
                        overview.OverdueLoansCount,
                        "Items loaned out past their due date."
                    ),
                    "/action-center?filter=loans"
                ),
                (
                    overview.MaintenanceDueCount,
                    NotificationType.MaintenanceDue,
                    "maintenance-due",
                    overview.MaintenanceDueCount == 1
                        ? "1 maintenance task due"
                        : $"{overview.MaintenanceDueCount} maintenance tasks due",
                    FormatItemList(
                        overview.DueMaintenanceSchedules.Select(m => m.Title),
                        overview.MaintenanceDueCount,
                        "Scheduled upkeep tasks need attention."
                    ),
                    "/action-center?filter=maintenance"
                ),
                (
                    overview.ExpiringCoverageCount,
                    NotificationType.CoverageExpiring,
                    "expiring-coverage",
                    overview.ExpiringCoverageCount == 1
                        ? "1 warranty or return expiring"
                        : $"{overview.ExpiringCoverageCount} warranties or returns expiring",
                    FormatItemList(
                        overview.ExpiringCoverages.Select(c => c.Name),
                        overview.ExpiringCoverageCount,
                        "Coverage or return windows are ending soon."
                    ),
                    "/action-center?filter=warranties"
                ),
                (
                    overview.LowStockCount,
                    NotificationType.LowStock,
                    "low-stock",
                    overview.LowStockCount == 1
                        ? "1 low-stock item"
                        : $"{overview.LowStockCount} low-stock items",
                    FormatItemList(
                        overview.LowStockItems.Select(s => s.Name),
                        overview.LowStockCount,
                        "Consumables have fallen below minimum stock."
                    ),
                    "/action-center?filter=low-stock"
                ),
            };

            foreach (var alert in categoryAlerts)
            {
                if (alert.Count <= 0)
                {
                    continue;
                }

                await notificationService!.NotifyAsync(
                    new CreateNotificationInput(
                        userId,
                        alert.Type,
                        alert.Title,
                        alert.Body,
                        ActionUrl: alert.ActionUrl,
                        DeduplicationKey: $"{alert.KeyPrefix}:{localDate:yyyyMMdd}",
                        BridgeToWebPush: true
                    ),
                    cancellationToken
                );
            }
        }
    }

    private static DateOnly ResolveLocalDate(DateTimeOffset utcNow, string? timeZoneId)
    {
        if (
            !string.IsNullOrWhiteSpace(timeZoneId)
            && TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId.Trim(), out var tz)
        )
        {
            return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, tz).DateTime);
        }

        return DateOnly.FromDateTime(utcNow.UtcDateTime);
    }

    private static string FormatInAppDigestBody(ActionCenterOverviewDto overview)
    {
        var parts = new List<string>();
        if (overview.OverdueLoansCount > 0)
        {
            parts.Add($"{overview.OverdueLoansCount} overdue loan(s)");
        }
        if (overview.MaintenanceDueCount > 0)
        {
            parts.Add($"{overview.MaintenanceDueCount} maintenance due");
        }
        if (overview.ExpiringCoverageCount > 0)
        {
            parts.Add($"{overview.ExpiringCoverageCount} expiring coverage");
        }
        if (overview.LowStockCount > 0)
        {
            parts.Add($"{overview.LowStockCount} low stock");
        }
        if (overview.OutOfPlaceCount > 0)
        {
            parts.Add($"{overview.OutOfPlaceCount} checked out");
        }

        return parts.Count == 0
            ? "All clear — no overdue loans, due maintenance, expiring coverage, or low-stock alerts."
            : $"Summary: {string.Join(", ", parts)}.";
    }

    private static string FormatItemList(IEnumerable<string> names, int totalCount, string fallback)
    {
        var sample = names.Where(n => !string.IsNullOrWhiteSpace(n)).Take(2).ToList();
        if (sample.Count == 0)
        {
            return fallback;
        }

        var remaining = Math.Max(0, totalCount - sample.Count);
        return remaining > 0
            ? $"{string.Join(", ", sample)} (+{remaining} more)"
            : string.Join(", ", sample);
    }

    private async Task TrySendUserPushDigestAsync(
        Guid userId,
        int coverageWindowDays,
        string subject,
        string tag,
        bool onlyWhenAlertsExist,
        CancellationToken cancellationToken
    )
    {
        if (pushNotificationService is null)
        {
            return;
        }

        try
        {
            var overview = await GetOverviewInternalAsync(
                userId,
                coverageWindowDays,
                cancellationToken
            );

            if (onlyWhenAlertsExist && overview.TotalAlertsCount <= 0)
            {
                return;
            }

            var body = BuildPushSummaryBody(overview);
            await pushNotificationService.SendToUserAsync(
                userId,
                new PushNotificationMessage(
                    Title: subject,
                    Body: TruncateForPush(body, 220),
                    Url: "/action-center",
                    Tag: tag,
                    Urgency: PushNotificationUrgency.Normal
                ),
                cancellationToken
            );
        }
        catch
        {
            // Push notification failures must not fail channel digests or scheduled runs
        }
    }

    private static string BuildPushSummaryBody(ActionCenterOverviewDto overview)
    {
        if (overview.TotalAlertsCount <= 0)
        {
            return "All clear — 0 active Action Center alerts.";
        }

        var parts = new List<string>();
        if (overview.OverdueLoansCount > 0)
        {
            parts.Add($"{overview.OverdueLoansCount} overdue loans");
        }
        if (overview.MaintenanceDueCount > 0)
        {
            parts.Add($"{overview.MaintenanceDueCount} maintenance due");
        }
        if (overview.ExpiringCoverageCount > 0)
        {
            parts.Add($"{overview.ExpiringCoverageCount} expiring coverages");
        }
        if (overview.LowStockCount > 0)
        {
            parts.Add($"{overview.LowStockCount} low stock");
        }
        if (overview.OutOfPlaceCount > 0)
        {
            parts.Add($"{overview.OutOfPlaceCount} out of place");
        }

        return parts.Count > 0
            ? $"{overview.TotalAlertsCount} active alerts: {string.Join(" · ", parts)}"
            : $"{overview.TotalAlertsCount} active Action Center alerts.";
    }

    private static string TruncateForPush(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Length <= maxLength
            ? value
            : string.Concat(value.AsSpan(0, maxLength - 3), "...");
    }

    private static void ValidateChannelConfiguration(
        string name,
        NotificationChannelType type,
        string? endpointUrl,
        string? accessTokenOrKey,
        string? recipientOrUserKey,
        string? smtpHost
    )
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Channel name cannot be empty.", nameof(name));
        }

        switch (type)
        {
            case NotificationChannelType.Ntfy:
            case NotificationChannelType.SlackWebhook:
            case NotificationChannelType.DiscordWebhook:
            case NotificationChannelType.GenericWebhook:
                if (string.IsNullOrWhiteSpace(endpointUrl))
                {
                    throw new ArgumentException(
                        $"{type} requires a valid endpoint URL.",
                        nameof(endpointUrl)
                    );
                }
                break;

            case NotificationChannelType.Pushover:
                if (
                    string.IsNullOrWhiteSpace(accessTokenOrKey)
                    || string.IsNullOrWhiteSpace(recipientOrUserKey)
                )
                {
                    throw new ArgumentException(
                        "Pushover requires both an API token and a user/group key."
                    );
                }
                break;

            case NotificationChannelType.SmtpEmail:
                if (
                    string.IsNullOrWhiteSpace(smtpHost)
                    || string.IsNullOrWhiteSpace(recipientOrUserKey)
                )
                {
                    throw new ArgumentException(
                        "SMTP Email requires both an SMTP host and a recipient email address."
                    );
                }
                break;
        }
    }

    private static NotificationChannelDto MapChannelToDto(NotificationChannel c)
    {
        return new NotificationChannelDto(
            c.Id,
            c.OwnerId,
            c.Name,
            c.ChannelType,
            c.IsEnabled,
            c.IsSharedHouseholdChannel,
            c.EndpointUrl,
            !string.IsNullOrWhiteSpace(c.AccessTokenOrKey),
            c.RecipientOrUserKey,
            c.SmtpHost,
            c.SmtpPort,
            c.SmtpUsername,
            c.SmtpFromAddress,
            c.SmtpUseSsl,
            c.NotifyOnOverdueLoans,
            c.NotifyOnMaintenanceDue,
            c.NotifyOnExpiringWarranties,
            c.NotifyOnLowStock,
            c.EnableWeeklyDigest,
            c.DigestDayOfWeek,
            c.DigestHourUtc,
            c.LastTriggeredAt,
            c.LastDeliveryStatus,
            c.CreatedAt,
            c.ModifiedAt
        );
    }

    private static MaintenanceDueStatus CalculateDueStatus(
        DateTimeOffset nextDueAt,
        DateTimeOffset utcNow,
        bool isActive
    )
    {
        if (!isActive)
        {
            return MaintenanceDueStatus.Paused;
        }

        if (nextDueAt < utcNow)
        {
            return MaintenanceDueStatus.Overdue;
        }

        if (nextDueAt <= utcNow.AddDays(14))
        {
            return MaintenanceDueStatus.DueSoon;
        }

        return MaintenanceDueStatus.UpToDate;
    }

    private static string? ResolveLocationPath(
        Guid? locationId,
        Dictionary<Guid, LocationNode> locationMap
    )
    {
        if (!locationId.HasValue || !locationMap.TryGetValue(locationId.Value, out var node))
        {
            return null;
        }

        var segments = new List<string>();
        LocationNode? current = node;
        while (current != null)
        {
            segments.Add(current.Name);
            current =
                current.ParentId.HasValue
                && locationMap.TryGetValue(current.ParentId.Value, out var p)
                    ? p
                    : null;
        }

        segments.Reverse();
        return string.Join(" / ", segments);
    }

    private static HashSet<Guid> ComputeAccessibleLocationIds(
        IReadOnlyList<LocationNode> allLocations,
        Guid? userId
    )
    {
        var locationMap = allLocations.ToDictionary(l => l.Id);
        var accessibleIds = new HashSet<Guid>();

        foreach (var loc in allLocations)
        {
            if (IsLocationAccessible(loc, locationMap, userId))
            {
                accessibleIds.Add(loc.Id);
            }
        }

        return accessibleIds;
    }

    private static bool IsLocationAccessible(
        LocationNode node,
        Dictionary<Guid, LocationNode> locationMap,
        Guid? userId
    )
    {
        var current = node;
        while (current != null)
        {
            if (current.IsPrivate)
            {
                if (!userId.HasValue || current.OwnerId != userId.Value)
                {
                    return false;
                }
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

    private async Task<bool> IsUserAdminAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await dbContext
            .Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.IsAdmin, u.Role })
            .FirstOrDefaultAsync(cancellationToken);

        return user is not null
            && (
                user.IsAdmin
                || string.Equals(user.Role, AppRoles.Admin, StringComparison.OrdinalIgnoreCase)
            );
    }
}
