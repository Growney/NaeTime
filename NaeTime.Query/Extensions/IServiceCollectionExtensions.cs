using Microsoft.Extensions.DependencyInjection.Extensions;
using NaeTime.Query;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Projections;
using NaeTime.Query.Projections;

namespace Microsoft.Extensions.DependencyInjection;
public static class IServiceCollectionExtensions
{
    public static IServiceCollection AddNaeTimeQueries(this IServiceCollection services)
    {
        services.AddTransient<IHardwareQueryHandler, HardwareQueryHandler>();
        services.AddTransient<IPilotQueryHandler, PilotQueryHandler>();
        services.AddTransient<ITrackQueryHandler, TrackQueryHandler>();
        services.AddTransient<ITimingQueryHandler, TimingQueryHandler>();
        services.AddTransient<ISessionQueryHandler, SessionQueryHandler>();
        services.AddTransient<ITuningQueryHandler, TuningQueryHandler>();

        // Pulled when read rather than live, so a reaction reading it sees the event it's handling.
        services.TryAddTransient<IOpenPracticeProjection, OpenPracticeProjection>();
        services.AddSingletonLiveProjection<IDetectorProjection, DetectorProjection>();
        services.AddSingletonLiveProjection<IImmersionRCProjection, ImmersionRCProjection>();
        services.AddSingletonLiveProjection<IPilotProjection, PilotProjection>();
        services.AddSingletonLiveProjection<ITrackProjection, TrackProjection>();
        services.AddSingletonLiveProjection<ISessionProjection, SessionProjection>();
        services.TryAddTransient<ITimingProjection, TimingProjection>();
        services.AddSingletonLiveProjection<ITimerConfigurationProjection, TimerConfigurationProjection>();
        services.AddSingletonLiveProjection<ITimerDetailsProjection, TimerDetailsProjection>();
        services.AddSingletonLiveProjection<INaeTimeNodeProjection, NaeTimeNodeProjection>();
        services.AddSingletonLiveProjection<IFPVGateProjection, FPVGateProjection>();
        services.AddSingletonLiveProjection<IInterfaceProjection, InterfaceProjection>();
        services.AddSingletonLiveProjection<IELRSBackpackProjection, ELRSBackpackProjection>();
        services.AddSingletonLiveProjection<ITuningProfileProjection, TuningProfileProjection>();

        return services;
    }
}
