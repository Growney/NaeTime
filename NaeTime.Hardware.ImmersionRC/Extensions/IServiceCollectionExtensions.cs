using ImmersionRC.LapRF.Extensions;
using NaeTime.Hardware.ImmersionRC;
using NaeTime.Hardware.ImmersionRC.Abstractions;

namespace Microsoft.Extensions.DependencyInjection;
public static class IServiceCollectionExtensions
{
    public static IServiceCollection AddImmersionRCHardware(this IServiceCollection services)
    {
        services.AddHostedService<LapRFManager>();
        services.AddTransient<ILapRFConnectionFactory, LapRFConnectionFactory>();
        services.AddSingleton<ILapRFConnectionProvider, LapRFConnectionProvider>();
        services.AddImmersionRCLapRF();

        services.AddHostedService<ImmersionRCLapRFLaneSettingsBackgroundService>();
        services.AddHostedService<ImmersionRCLapRFLaneConfigurationResyncBackgroundService>();

        return services;
    }
}
