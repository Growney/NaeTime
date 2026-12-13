using Microsoft.Extensions.Configuration;
using NaeTime.Online.Abstractions;
using NaeTime.Online.Client;
using NaeTime.Online.Client.Authentication;
using NaeTime.Online.Client.Links;
using NaeTime.Online.Client.Pilots;
using NaeTime.Online.Client.Sync;

namespace Microsoft.Extensions.DependencyInjection;

public static class NaeTimeOnlineClientServiceCollectionExtensions
{
    /// <summary>
    /// Lets the device sign in to NaeTime Online, publish and start sessions there and sync their timing. Configured from the <c>NaeTimeOnline</c> section.
    /// Needs the event store, the NaeTime commands and queries and the integration event channel.
    /// </summary>
    public static IServiceCollection AddNaeTimeOnlineClient(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<NaeTimeOnlineOptions>(configuration.GetSection(NaeTimeOnlineOptions.SectionName));
        services.AddHttpClient(OnlineAuthenticationService.HttpClientName, x => x.Timeout = TimeSpan.FromSeconds(30));

        services.AddSingleton<OnlineTokenStore>();
        services.AddSingleton<OnlineAuthenticationService>();
        services.AddSingleton<OnlineApiClient>();
        services.AddSingleton<OnlineDeviceIdentity>();
        services.AddSingletonLiveProjection<OnlineSessionLinkProjection>();

        services.AddSingleton<OnlineSyncService>();
        services.AddHostedService(x => x.GetRequiredService<OnlineSyncService>());

        services.AddSingleton<OnlinePilotImporter>();
        services.AddSingleton<OnlinePilotLinker>();
        services.AddHostedService<OnlinePilotImportService>();

        services.AddTransient<IOnlineQueryHandler, OnlineQueryHandler>();
        services.AddTransient<IOnlineCommandHandler, OnlineCommandHandler>();

        return services;
    }
}
