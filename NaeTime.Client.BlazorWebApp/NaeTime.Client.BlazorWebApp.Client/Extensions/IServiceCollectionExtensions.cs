using Microsoft.Extensions.DependencyInjection;
using NaeTime.Client.BlazorWebApp.Client.ActiveSession;
using NaeTime.Client.BlazorWebApp.Client.Clients;
using NaeTime.Query.Abstractions;
using NaeTime.Command.Abstractions;

namespace Microsoft.Extensions.DependencyInjection;

public static class IServiceCollectionExtensions
{
    public static IServiceCollection AddApiClients(this IServiceCollection services)
    {
        // Query handlers
        services.AddScoped<IHardwareQueryHandler, HardwareQueryClient>();
        services.AddScoped<ITimingQueryHandler, TimingQueryClient>();
        services.AddScoped<IPilotQueryHandler, PilotQueryClient>();
        services.AddScoped<ISessionQueryHandler, SessionQueryClient>();
        services.AddScoped<ITrackQueryHandler, TrackQueryClient>();
        services.AddScoped<IRssiQueryHandler, RssiQueryClient>();
        services.AddScoped<IClockSyncQueryHandler, ClockSyncQueryClient>();
        services.AddScoped<ITuningQueryHandler, TuningQueryClient>();

        // Command handlers
        services.AddScoped<IImmersionRCLapRFCommandHandler, ImmersionRCCommandClient>();
        services.AddScoped<INaeTimeNodeCommandHandler, NaeTimeNodeCommandClient>();
        services.AddScoped<IFPVGateCommandHandler, FPVGateCommandClient>();
        services.AddScoped<IOpenPracticeCommandHandler, OpenPracticeCommandClient>();
        services.AddScoped<IPilotCommandHandler, PilotCommandClient>();
        services.AddScoped<ISessionsCommandHandler, SessionsCommandClient>();
        services.AddScoped<ITrackCommandHandler, TrackCommandClient>();
        services.AddScoped<IELRSBackpackInterfaceCommandHandler, ELRSBackpackInterfaceCommandClient>();
        services.AddScoped<IDetectionCommandHandler, DetectionCommandClient>();
        services.AddScoped<IRssiCommandHandler, RssiCommandClient>();
        services.AddScoped<ITuningCommandHandler, TuningCommandClient>();

        // NaeTime Online
        services.AddScoped<OnlineClient>();
        services.AddScoped<NaeTime.Online.Abstractions.IOnlineQueryHandler>(x => x.GetRequiredService<OnlineClient>());
        services.AddScoped<NaeTime.Online.Abstractions.IOnlineCommandHandler>(x => x.GetRequiredService<OnlineClient>());

        // Hardware
        services.AddScoped<NaeTime.Hardware.Abstractions.INaeTimeNodeProbe, NaeTimeNodeProbeClient>();
        services.AddScoped<NaeTime.Hardware.Abstractions.IFPVGateProbe, FPVGateProbeClient>();

        return services;
    }

    /// <summary>
    /// Registers the quick link providers used by the active session menu. Add a provider here for each new session type.
    /// </summary>
    public static IServiceCollection AddActiveSessionLinks(this IServiceCollection services)
    {
        services.AddSingleton<IActiveSessionLinkProvider, OpenPracticeActiveSessionLinkProvider>();

        return services;
    }
}
