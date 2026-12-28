using App.Core.ActionCenter;
using App.Core.Authentication;
using App.Core.Intake;
using App.Core.Push;
using App.Core.Storage;
using App.Infrastructure.Authentication;
using App.Infrastructure.Intake;
using App.Infrastructure.Notifications;
using App.Infrastructure.Push;
using App.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace App.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddInfrastructureServices(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        services.AddSingleton<IJwtTokenService, JwtTokenService>();

        services.Configure<OidcOptions>(configuration.GetSection(OidcOptions.SectionName));
        services.AddHttpClient<IOidcService, OidcService>();

        services.Configure<FileStorageOptions>(
            configuration.GetSection(FileStorageOptions.SectionName)
        );
        services.AddSingleton<IFileStorageService, LocalDiskFileStorageService>();
        services.AddSingleton<IImageProcessingService, ImageProcessingService>();

        services.Configure<NotificationDispatcherOptions>(
            configuration.GetSection(NotificationDispatcherOptions.SectionName)
        );
        services
            .AddHttpClient<INotificationDispatcher, NotificationDispatcher>()
            .ConfigurePrimaryHttpMessageHandler(() =>
                new HttpClientHandler { AllowAutoRedirect = false }
            );

        services.Configure<WebPushOptions>(configuration.GetSection(WebPushOptions.SectionName));
        services.AddHttpClient<IWebPushClient, WebPushClient>();

        services.Configure<BarcodeLookupOptions>(
            configuration.GetSection(BarcodeLookupOptions.SectionName)
        );
        services.AddHttpClient<IExternalBarcodeProvider, ExternalBarcodeProvider>();

        services
            .AddHttpClient<IThumbnailImportService, ThumbnailImportService>()
            .ConfigurePrimaryHttpMessageHandler(() =>
                new HttpClientHandler { AllowAutoRedirect = false }
            );

        services.Configure<AiVisionOptions>(configuration.GetSection(AiVisionOptions.SectionName));
        services
            .AddHttpClient<IVisionIntakeService, VisionIntakeService>()
            .ConfigurePrimaryHttpMessageHandler(() =>
                new HttpClientHandler { AllowAutoRedirect = false }
            );

        return services;
    }
}
