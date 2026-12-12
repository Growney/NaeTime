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
        services.AddConstantReactionClass<ActiveSessionReactions>();
        services.AddConstantReactionClass<TrackReactions>();
        services.AddConstantReactionClass<ElrsBackpackConnectorReactions>();
        services.AddConstantReactionClass<ImmersionRCLapRFConnectorReactions>();
        services.AddConstantReactionClass<ImmersionRCLapRFLaneConnectorReactions>();
        services.AddConstantReactionClass<NaeTimeNodeConnectorReactions>();
        services.AddConstantReactionClass<NaeTimeNodeLaneConnectorReactions>();
        services.AddConstantReactionClass<NaeTimeNodeLanePilotColourReactions>();
        services.AddConstantReactionClass<TuningReactions>();

        return services;
    }
}
