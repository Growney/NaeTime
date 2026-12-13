using NaeTime.Command;
using NaeTime.Command.Abstractions;

namespace Microsoft.Extensions.DependencyInjection;

public static class IServiceCollectionExtensions
{
    public static IServiceCollection AddNaeTimeCommand(this IServiceCollection services)
    {
        services.AddTransient<IImmersionRCLapRFCommandHandler, ImmersionRCLapRFCommandHandler>();
        services.AddTransient<INaeTimeNodeCommandHandler, NaeTimeNodeCommandHandler>();
        services.AddTransient<IFPVGateCommandHandler, FPVGateCommandHandler>();
        services.AddTransient<IOpenPracticeCommandHandler, OpenPracticeCommandHandler>();
        services.AddTransient<IPilotCommandHandler, PilotCommandHandler>();
        services.AddTransient<ITrackCommandHandler, TrackCommandHandler>();
        services.AddTransient<ISessionsCommandHandler, SessionsCommandHandler>();
        services.AddTransient<IELRSBackpackInterfaceCommandHandler, ELRSBackpackInterfaceCommandHandler>();
        services.AddTransient<IDetectionCommandHandler, DetectionCommandHandler>();
        services.AddTransient<ITuningCommandHandler, TuningCommandHandler>();
        return services;
    }
}
