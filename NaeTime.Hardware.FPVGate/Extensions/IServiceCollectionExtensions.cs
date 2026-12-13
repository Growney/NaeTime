using NaeTime.Hardware.FPVGate;
using NaeTime.Hardware.FPVGate.Abstractions;

namespace Microsoft.Extensions.DependencyInjection;

public static class FPVGateServiceCollectionExtensions
{
    /// <summary>FPVGates, timed through the RotorHazard interface in their firmware.</summary>
    public static IServiceCollection AddFPVGateHardware(this IServiceCollection services)
    {
        services.AddHostedService<FPVGateManager>();
        services.AddTransient<IFPVGateConnectionFactory, FPVGateConnectionFactory>();
        services.AddSingleton<IFPVGateConnectionProvider, FPVGateConnectionProvider>();
        services.AddTransient<NaeTime.Hardware.Abstractions.IFPVGateProbe, FPVGateProbe>();

        services.AddHostedService<FPVGateLaneSettingsBackgroundService>();
        services.AddHostedService<FPVGateLaneConfigurationResyncBackgroundService>();

        return services;
    }
}
