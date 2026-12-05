using NaeTime.Announcer;
using NaeTime.Announcer.Abstractions;
using NaeTime.Announcer.Models;
using System.Threading.Channels;

namespace Microsoft.Extensions.DependencyInjection;
public static class IServiceCollectionExtensions
{
    public static IServiceCollection AddAnnouncer<TSpeechProvider>(this IServiceCollection services)
        where TSpeechProvider : class, ISpeechProvider
    {
        services.AddSingleton<ISpeechProvider, TSpeechProvider>();
        services.AddHostedService<Announcer>();
        services.AddSingleton<IAnnouncementFilter, AllowAllAnnouncementFilter>();

        services.AddSingleton(_ => Channel.CreateUnbounded<Announcement>(new UnboundedChannelOptions
        {
            SingleReader = false,
            SingleWriter = false
        }));

        services.AddHostedService<LiveDetectionAssignedToPilotAnnouncer>();
        services.AddHostedService<TimerConnectionStatusAnnouncer>();

        return services;
    }
}
