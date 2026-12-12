using EventDbLite.Abstractions;
using NaeTime.Events.Domain;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Query.Abstractions.Projections;
using QueryModels = NaeTime.Query.Abstractions.Models;

namespace NaeTime.Reactions;

public class ImmersionRCLapRFLaneConnectorReactions
{
    private static readonly ImmersionRCLapRFLaneSettings _none = new(null, null, null, null);

    private readonly IEventChannel _eventChannel;
    private readonly IProjectionProvider _projectionProvider;

    private PulledAllStreamProjection<IImmersionRCProjection>? _lapRFProjection;

    public ImmersionRCLapRFLaneConnectorReactions(IEventChannel eventChannel, IProjectionProvider projectionProvider)
    {
        _eventChannel = eventChannel ?? throw new ArgumentNullException(nameof(eventChannel));
        _projectionProvider = projectionProvider ?? throw new ArgumentNullException(nameof(projectionProvider));
    }

    // The request carries every setting asked of the lane; only those the LapRF hasn't confirmed it has are sent
    private async Task When(ImmersionRCLapRFLaneSettingsRequested requested)
    {
        _lapRFProjection = await _projectionProvider.CloneOrPull(_lapRFProjection);

        ImmersionRCLapRFLaneSettings confirmed = Confirmed(_lapRFProjection.Object.GetImmersionRCLapRFLane(requested.TimerId, requested.Lane));
        await PublishSettingsChangeRequested(requested.TimerId, requested.Lane, requested.Settings, confirmed);
    }

    private Task When(ImmersionRCLapRFLaneSettingsMismatch mismatch)
        => PublishSettingsChangeRequested(mismatch.TimerId, mismatch.Lane, mismatch.Desired, mismatch.Actual);

    private async Task When(ImmersionRCLapRFLaneSettingsConfirmed confirmed)
    {
        ImmersionRCLapRFLaneSettings settings = confirmed.Settings;
        await _eventChannel.PublishAsync(new ImmersionRCLapRFLaneConfigured(
            confirmed.TimerId,
            confirmed.Lane,
            settings.IsEnabled ?? false,
            settings.Frequency?.BandId,
            settings.Frequency?.FrequencyInMHz ?? 0,
            settings.Threshold ?? 0f,
            settings.Gain ?? 0));
    }

    private async Task When(ImmersionRCLapRFConfigurationUnconfirmed unconfirmed)
    {
        await _eventChannel.PublishAsync(new ImmersionRCLapRFLaneConfigurationResyncRequested(unconfirmed.TimerId));
    }

    private static ImmersionRCLapRFLaneSettings Confirmed(QueryModels.ImmersionRCLapRFLane? lane)
        => lane is null
            ? _none
            : new(lane.IsEnabled.Confirmed,
                lane.FrequencyInMHz.Confirmed is int frequency ? new TimerLaneFrequency(lane.BandId.Confirmed, frequency) : null,
                lane.Gain.Confirmed,
                lane.Threshold.Confirmed);

    /// <returns>The value wanted if the lane doesn't have it, otherwise nothing.</returns>
    private static T? Change<T>(T? desired, T? actual)
        => desired is not null && !EqualityComparer<T?>.Default.Equals(desired, actual) ? desired : default;

    /// <summary>Asks the LapRF for every setting in <paramref name="desired"/> that's different in <paramref name="actual"/>, all at once.</summary>
    private async Task PublishSettingsChangeRequested(Guid timerId, byte lane, ImmersionRCLapRFLaneSettings desired, ImmersionRCLapRFLaneSettings actual)
    {
        TimerLaneFrequency? frequency = Change(desired.Frequency, actual.Frequency);

        ImmersionRCLapRFLaneSettingsChangeRequested change = new(timerId, lane,
            Change(desired.IsEnabled, actual.IsEnabled),
            frequency is null ? null : new(frequency.BandId, frequency.FrequencyInMHz),
            Change(desired.Gain, actual.Gain),
            Change(desired.Threshold, actual.Threshold));

        if (change == new ImmersionRCLapRFLaneSettingsChangeRequested(timerId, lane, null, null, null, null))
        {
            return;
        }

        await _eventChannel.PublishAsync(change);
    }
}
