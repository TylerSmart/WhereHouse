using App.Core.Account;
using App.Core.ActionCenter;
using App.Core.Attachments;
using App.Core.Authentication;
using App.Core.Categories;
using App.Core.Checkouts;
using App.Core.Insurance;
using App.Core.Intake;
using App.Core.Items;
using App.Core.Lifecycle;
using App.Core.Loadouts;
using App.Core.Locations;
using App.Core.Maintenance;
using App.Core.Notifications;
using App.Core.Portability;
using App.Core.Push;
using App.Core.QrCodes;
using App.Core.Search;
using App.Data.Auditing;
using App.Data.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace App.Data;

public static class DataServiceCollectionExtensions
{
    public static IServiceCollection AddDataServices(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<RegistrationOptions>(options =>
        {
            var section = configuration.GetSection(RegistrationOptions.SectionName);
            var modeValue = section["Mode"];
            if (Enum.TryParse<RegistrationMode>(modeValue, ignoreCase: true, out var parsedMode))
            {
                options.Mode = parsedMode;
            }

            var allowedEmails = section
                .GetSection("AllowedEmails")
                .GetChildren()
                .Select(c => c.Value)
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v!)
                .ToArray();
            if (allowedEmails.Length > 0)
            {
                options.AllowedEmails = allowedEmails;
            }

            if (
                bool.TryParse(
                    section["GrantAdminOnOpenRegistration"],
                    out var grantAdminOnOpenRegistration
                )
            )
            {
                options.GrantAdminOnOpenRegistration = grantAdminOnOpenRegistration;
            }
        });
        services.AddScoped<AuditSaveChangesInterceptor>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IPersonalAccessTokenService, PersonalAccessTokenService>();
        services.AddScoped<IMcpOAuthService, McpOAuthService>();
        services.AddScoped<IUserInviteService, UserInviteService>();
        services.AddScoped<IUserManagementService, UserManagementService>();
        services.AddScoped<IUserDeletionHandler, WhereHouseUserDeletionHandler>();
        services.AddScoped<ILocationService, LocationService>();
        services.AddScoped<ICategoryService, CategoryService>();
        services.AddScoped<IItemService, ItemService>();
        services.AddScoped<IAttachmentService, AttachmentService>();
        services.AddScoped<ISearchService, SearchService>();
        services.AddScoped<IQrCodeService, QrCodeService>();
        services.AddScoped<IScanService, ScanService>();
        services.AddScoped<IBarcodeLookupService, BarcodeLookupService>();
        services.AddScoped<IRapidIntakeService, RapidIntakeService>();
        services.AddScoped<IDataPortabilityService, DataPortabilityService>();
        services.AddScoped<ICheckoutService, CheckoutService>();
        services.AddScoped<ILoadoutService, LoadoutService>();
        services.AddScoped<ILifecycleService, LifecycleService>();
        services.AddScoped<IMaintenanceService, MaintenanceService>();
        services.AddScoped<IInsuranceExportService, InsuranceExportService>();
        services.AddScoped<IActionCenterService, ActionCenterService>();
        services.AddScoped<IPushNotificationService, PushNotificationService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<App.Core.ActionCenter.IWebhookEventService, WebhookEventService>();
        services.AddScoped<
            App.Core.Integrations.IHomeAssistantIntegrationService,
            HomeAssistantIntegrationService
        >();

        if (
            string.Equals(
                configuration["UseInMemoryDatabase"],
                "true",
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            var inMemoryDbName = configuration["InMemoryDatabaseName"] ?? "WhereHouse_Testing";
            services.AddDbContext<AppDbContext>(
                (provider, options) =>
                {
                    options.UseInMemoryDatabase(inMemoryDbName);
                    options.AddInterceptors(
                        provider.GetRequiredService<AuditSaveChangesInterceptor>()
                    );
                }
            );

            return services;
        }

        var connectionString =
            ResolveConfiguredConnectionString(configuration)
            ?? "Server=localhost,14430;Database=WhereHouse;User Id=sa;Password=WhereHouse_Local_Dev_1;TrustServerCertificate=True;Encrypt=True;Application Name=WhereHouse;";

        services.AddDbContext<AppDbContext>(
            (provider, options) =>
            {
                options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure());
                options.AddInterceptors(provider.GetRequiredService<AuditSaveChangesInterceptor>());
            }
        );

        return services;
    }

    public static string? ResolveConfiguredConnectionString(IConfiguration configuration)
    {
        var appName = configuration["App:Name"];
        return FirstConfigured(
            configuration.GetConnectionString("DefaultConnection"),
            configuration["ConnectionString:DefaultConnection"],
            configuration.GetConnectionString("WhereHouse"),
            configuration["ConnectionString:WhereHouse"],
            !string.IsNullOrWhiteSpace(appName) ? configuration.GetConnectionString(appName) : null,
            !string.IsNullOrWhiteSpace(appName)
                ? configuration[$"ConnectionString:{appName}"]
                : null
        );
    }

    private static string? FirstConfigured(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (
                !string.IsNullOrWhiteSpace(candidate)
                && !string.Equals(candidate, "REPLACE_ME", StringComparison.OrdinalIgnoreCase)
            )
            {
                return candidate;
            }
        }

        return null;
    }
}
