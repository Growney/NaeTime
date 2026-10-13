using NaeTime.Events.Integration.Abstractions;
using NaeTime.Events.Integration.Channel;
using System.Threading.Channels;

namespace Microsoft.Extensions.DependencyInjection;

public static class IServiceCollectionExtensions
{
    public static IServiceCollection AddEventChannel(this IServiceCollection services)
    {
        services.AddSingleton(_ => System.Threading.Channels.Channel.CreateUnbounded<EventEnvelope>(new UnboundedChannelOptions
        {
            SingleReader = false,
            SingleWriter = false
        }));
        services.AddSingleton<EventChannel>();
        services.AddSingleton<IEventChannel>(sp => sp.GetRequiredService<EventChannel>());
        services.AddSingleton(sp => sp.GetRequiredService<Channel<EventEnvelope>>().Reader);
        services.AddSingleton(sp => sp.GetRequiredService<Channel<EventEnvelope>>().Writer);

        return services;
    }
}
