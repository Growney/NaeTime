using NaeTime.Reactions;

namespace Microsoft.Extensions.DependencyInjection;
public static class IServiceCollectionExtensions
{
    public static IServiceCollection AddNaeTimeEventReactions(this IServiceCollection services)
    {
        services.AddEventChannel();

        services.AddConstantReactionClass<OpenPracticeReactions>();
        services.AddConstantReactionClass<OpenPracticeRaceReactions>();
        services.AddHostedService<RaceStartNotifier>();
        services.AddHostedService<RaceTimeoutNotifier>();
        // A singleton so its projections stay warm between events; reactions are handled one at a time so it's never used concurrently.
        services.AddSingleton<TimingReactions>();
        services.AddConstantReactionClass<TimingReactions>();
        services.AddConstantReactionClass<TimerStatusReactions>();
        services.AddConstantReactionClass<SessionLaneReactions>();
        services.AddConstantReactionClass<SessionDetailsReactions>();
        services.AddConstantReactionClass<PilotDetailsReactions>();
        services.AddConstantReactionClass<ActiveSessionReactions>();
        services.AddConstantReactionClass<TrackReactions>();
        // Singletons so the projections they keep are pulled on from where they got to, rather than rebuilt from the start for every event
        services.AddSingleton<ElrsBackpackConnectorReactions>();
        services.AddConstantReactionClass<ElrsBackpackConnectorReactions>();
        services.AddSingleton<ImmersionRCLapRFConnectorReactions>();
        services.AddConstantReactionClass<ImmersionRCLapRFConnectorReactions>();
        services.AddSingleton<ImmersionRCLapRFLaneConnectorReactions>();
        services.AddConstantReactionClass<ImmersionRCLapRFLaneConnectorReactions>();
        services.AddSingleton<NaeTimeNodeConnectorReactions>();
        services.AddConstantReactionClass<NaeTimeNodeConnectorReactions>();
        services.AddSingleton<NaeTimeNodeLaneConnectorReactions>();
        services.AddConstantReactionClass<NaeTimeNodeLaneConnectorReactions>();
        services.AddConstantReactionClass<NaeTimeNodeLanePilotColourReactions>();
        services.AddSingleton<FPVGateConnectorReactions>();
        services.AddConstantReactionClass<FPVGateConnectorReactions>();
        services.AddSingleton<FPVGateLaneConnectorReactions>();
        services.AddConstantReactionClass<FPVGateLaneConnectorReactions>();
        services.AddConstantReactionClass<TuningReactions>();

        return services;
    }
}
