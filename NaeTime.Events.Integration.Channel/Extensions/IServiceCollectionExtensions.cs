using NaeTime.Events.Integration.Abstractions;
using NaeTime.Events.Integration.Channel;

namespace Microsoft.Extensions.DependencyInjection;

public static class IServiceCollectionExtensions
{
    public static IServiceCollection AddEventChannel(this IServiceCollection services)
    {
        services.AddSingleton<EventChannel>();
        services.AddSingleton<IEventChannel>(sp => sp.GetRequiredService<EventChannel>());

        return services;
    }
}
