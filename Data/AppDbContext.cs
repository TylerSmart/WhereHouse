using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<PersonalAccessToken> PersonalAccessTokens => Set<PersonalAccessToken>();

    public DbSet<McpOAuthClient> McpOAuthClients => Set<McpOAuthClient>();

    public DbSet<McpOAuthAuthorizationCode> McpOAuthAuthorizationCodes =>
        Set<McpOAuthAuthorizationCode>();

    public DbSet<McpOAuthToken> McpOAuthTokens => Set<McpOAuthToken>();

    public DbSet<LocationNode> LocationNodes => Set<LocationNode>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<CategoryAttributeTemplate> CategoryAttributeTemplates =>
        Set<CategoryAttributeTemplate>();

    public DbSet<InventoryItem> InventoryItems => Set<InventoryItem>();

    public DbSet<ItemAttributeValue> ItemAttributeValues => Set<ItemAttributeValue>();

    public DbSet<ItemAttachment> ItemAttachments => Set<ItemAttachment>();

    public DbSet<QrCode> QrCodes => Set<QrCode>();

    public DbSet<CheckoutLog> CheckoutLogs => Set<CheckoutLog>();

    public DbSet<Loadout> Loadouts => Set<Loadout>();

    public DbSet<LoadoutItem> LoadoutItems => Set<LoadoutItem>();

    public DbSet<MaintenanceSchedule> MaintenanceSchedules => Set<MaintenanceSchedule>();

    public DbSet<MaintenanceLog> MaintenanceLogs => Set<MaintenanceLog>();

    public DbSet<NotificationChannel> NotificationChannels => Set<NotificationChannel>();

    public DbSet<NotificationDeliveryLog> NotificationDeliveryLogs =>
        Set<NotificationDeliveryLog>();

    public DbSet<UserInvite> UserInvites => Set<UserInvite>();

    public DbSet<PushVapidConfiguration> PushVapidConfigurations => Set<PushVapidConfiguration>();

    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();

    public DbSet<UserNotification> UserNotifications => Set<UserNotification>();

    public DbSet<UserNotificationPreference> UserNotificationPreferences =>
        Set<UserNotificationPreference>();

    public DbSet<CachedBarcodeProduct> CachedBarcodeProducts => Set<CachedBarcodeProduct>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
