using EventDbLite.Abstractions;
using NaeTime.Events.Domain;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Query.Abstractions.Projections;
using QueryModels = NaeTime.Query.Abstractions.Models;

namespace NaeTime.Reactions;

/// <summary>Sends what's asked of an FPVGate lane to the gate, and asks for the gate's settings again when it (re)connects.</summary>
public class FPVGateLaneConnectorReactions
{
    private static readonly FPVGateLaneSettings _none = new(null, null, null, null);

    private readonly IEventChannel _eventChannel;
    private readonly IProjectionProvider _projectionProvider;

    private PulledAllStreamProjection<IFPVGateProjection>? _gateProjection;

    public FPVGateLaneConnectorReactions(IEventChannel eventChannel, IProjectionProvider projectionProvider)
    {
        _eventChannel = eventChannel ?? throw new ArgumentNullException(nameof(eventChannel));
        _projectionProvider = projectionProvider ?? throw new ArgumentNullException(nameof(projectionProvider));
    }

    // The request carries every setting asked of the lane; only those the gate hasn't confirmed it has are sent
    private async Task When(FPVGateLaneSettingsRequested requested)
    {
        _gateProjection = await _projectionProvider.CloneOrPull(_gateProjection);

        FPVGateLaneSettings confirmed = Confirmed(_gateProjection.Object.GetFPVGateLane(requested.TimerId, requested.Lane));
        await PublishSettingsChangeRequested(requested.TimerId, requested.Lane, requested.Settings, confirmed);
    }

    private Task When(FPVGateLaneSettingsMismatch mismatch)
        => PublishSettingsChangeRequested(mismatch.TimerId, mismatch.Lane, mismatch.Desired, mismatch.Actual);

    private async Task When(FPVGateLaneSettingsConfirmed confirmed)
    {
        FPVGateLaneSettings settings = confirmed.Settings;
        await _eventChannel.PublishAsync(new FPVGateLaneConfigured(
            confirmed.TimerId,
            confirmed.Lane,
            settings.IsEnabled ?? false,
            settings.Frequency?.BandId,
            settings.Frequency?.FrequencyInMHz ?? 0,
            settings.EntryThreshold ?? 0,
            settings.ExitThreshold ?? 0));
    }

    private async Task When(FPVGateConfigurationUnconfirmed unconfirmed)
    {
        await _eventChannel.PublishAsync(new FPVGateLaneConfigurationResyncRequested(unconfirmed.TimerId));
    }

    private static FPVGateLaneSettings Confirmed(QueryModels.FPVGateLane? lane)
        => lane is null
            ? _none
            : new(lane.IsEnabled.Confirmed,
                lane.FrequencyInMHz.Confirmed is int frequency ? new TimerLaneFrequency(lane.BandId.Confirmed, frequency) : null,
                lane.EntryThreshold.Confirmed,
                lane.ExitThreshold.Confirmed);

    /// <returns>The value wanted if the lane doesn't have it, otherwise nothing.</returns>
    private static T? Change<T>(T? desired, T? actual)
        => desired is not null && !EqualityComparer<T?>.Default.Equals(desired, actual) ? desired : default;

    /// <summary>Asks the gate for every setting in <paramref name="desired"/> that's different in <paramref name="actual"/>, all at once.</summary>
    private async Task PublishSettingsChangeRequested(Guid timerId, byte lane, FPVGateLaneSettings desired, FPVGateLaneSettings actual)
    {
        TimerLaneFrequency? frequency = Change(desired.Frequency, actual.Frequency);

        FPVGateLaneSettingsChangeRequested change = new(timerId, lane,
            Change(desired.IsEnabled, actual.IsEnabled),
            frequency is null ? null : new(frequency.BandId, frequency.FrequencyInMHz),
            Change(desired.EntryThreshold, actual.EntryThreshold),
            Change(desired.ExitThreshold, actual.ExitThreshold));

        if (change == new FPVGateLaneSettingsChangeRequested(timerId, lane, null, null, null, null))
        {
            return;
        }

        await _eventChannel.PublishAsync(change);
    }
}
