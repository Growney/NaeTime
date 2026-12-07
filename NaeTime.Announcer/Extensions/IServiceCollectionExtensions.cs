using NaeTime.Announcer;
using NaeTime.Announcer.Abstractions;
using NaeTime.Announcer.Models;
using System.Threading.Channels;

namespace Microsoft.Extensions.DependencyInjection;
public static class IServiceCollectionExtensions
{
    public static IServiceCollection AddAnnouncer<TSpeechProvider>(this IServiceCollection services)
        where TSpeechProvider : class, ISpeechProvider
        => services.AddAnnouncer<TSpeechProvider, NullTonePlayer>();

    public static IServiceCollection AddAnnouncer<TSpeechProvider, TTonePlayer>(this IServiceCollection services)
        where TSpeechProvider : class, ISpeechProvider
        where TTonePlayer : class, ITonePlayer
    {
        services.AddSingleton<ISpeechProvider, TSpeechProvider>();
        services.AddSingleton<ITonePlayer, TTonePlayer>();
        services.AddSingleton<AnnouncerQuietPeriod>();
        services.AddHostedService<Announcer>();
        services.AddSingleton<IAnnouncementFilter, AllowAllAnnouncementFilter>();

        services.AddSingleton(_ => Channel.CreateUnbounded<Announcement>(new UnboundedChannelOptions
        {
            SingleReader = false,
            SingleWriter = false
        }));

        services.AddHostedService<LiveLapAnnouncer>();
        services.AddHostedService<TimerConnectionStatusAnnouncer>();
        services.AddHostedService<RaceAnnouncer>();

        return services;
    }
}
