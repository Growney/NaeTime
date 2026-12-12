using EventDbLite.Abstractions;
using NaeTime.Events.Domain;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Query.Abstractions.Projections;
using QueryModels = NaeTime.Query.Abstractions.Models;

namespace NaeTime.Reactions;

public class NaeTimeNodeLaneConnectorReactions
{
    private static readonly NaeTimeNodeLaneSettings _none = new(null, null, null, null, null, null);

    private readonly IEventChannel _eventChannel;
    private readonly IProjectionProvider _projectionProvider;

    private PulledAllStreamProjection<INaeTimeNodeProjection>? _nodeProjection;

    public NaeTimeNodeLaneConnectorReactions(IEventChannel eventChannel, IProjectionProvider projectionProvider)
    {
        _eventChannel = eventChannel ?? throw new ArgumentNullException(nameof(eventChannel));
        _projectionProvider = projectionProvider ?? throw new ArgumentNullException(nameof(projectionProvider));
    }

    // The request carries every setting asked of the lane; only those the node hasn't confirmed it has are sent
    private async Task When(NaeTimeNodeLaneSettingsRequested requested)
    {
        _nodeProjection = await _projectionProvider.CloneOrPull(_nodeProjection);

        NaeTimeNodeLaneSettings confirmed = Confirmed(_nodeProjection.Object.GetNaeTimeNodeLane(requested.TimerId, requested.Lane));
        await PublishSettingsChangeRequested(requested.TimerId, requested.Lane, requested.Settings, confirmed);
    }

    private Task When(NaeTimeNodeLaneSettingsMismatch mismatch)
        => PublishSettingsChangeRequested(mismatch.TimerId, mismatch.Lane, mismatch.Desired, mismatch.Actual);

    private async Task When(NaeTimeNodeLaneSettingsConfirmed confirmed)
    {
        NaeTimeNodeLaneSettings settings = confirmed.Settings;
        await _eventChannel.PublishAsync(new NaeTimeNodeLaneConfigured(
            confirmed.TimerId,
            confirmed.Lane,
            settings.IsEnabled ?? false,
            settings.Frequency?.BandId,
            settings.Frequency?.FrequencyInMHz ?? 0,
            settings.EntryThreshold ?? 0,
            settings.ExitThreshold ?? 0));
    }

    private Task When(NaeTimeNodeAdcAttenuationRequested requested)
        => PublishAdcAttenuationChangeRequested(requested.TimerId, requested.Attenuation);
    private Task When(NaeTimeNodeAdcAttenuationMismatch mismatch)
        => PublishAdcAttenuationChangeRequested(mismatch.TimerId, mismatch.DesiredAttenuation);

    private async Task When(NaeTimeNodeLaneLearningResetRequested requested)
    {
        await _eventChannel.PublishAsync(new NaeTimeNodeLaneDetectionResetRequested(requested.TimerId, requested.Lane));
    }

    private async Task When(NaeTimeNodeConfigurationUnconfirmed unconfirmed)
    {
        await _eventChannel.PublishAsync(new NaeTimeNodeLaneConfigurationResyncRequested(unconfirmed.TimerId));
    }

    private async Task PublishAdcAttenuationChangeRequested(Guid timerId, byte attenuation)
    {
        await _eventChannel.PublishAsync(new NaeTimeNodeAdcAttenuationChangeRequested(timerId, attenuation));
    }

    private static NaeTimeNodeLaneSettings Confirmed(QueryModels.NaeTimeNodeLane? lane)
    {
        if (lane is null)
        {
            return _none;
        }

        QueryModels.NaeTimeNodeDetectionSettings? detection = lane.Detection.Confirmed;
        return new(lane.IsEnabled.Confirmed,
            lane.FrequencyInMHz.Confirmed is int frequency ? new TimerLaneFrequency(lane.BandId.Confirmed, frequency) : null,
            lane.EntryThreshold.Confirmed,
            lane.ExitThreshold.Confirmed,
            lane.PassColour.Confirmed,
            detection is null ? null : new(detection.IsAutomatic, detection.EntryPercent, detection.ExitPercent, detection.AcceptPercent, detection.TimingPercent,
                detection.MinimumPeakHeight, detection.PoweredMargin, detection.FlyingMovement, detection.MergeMilliseconds));
    }

    /// <returns>The value wanted if the lane doesn't have it, otherwise nothing.</returns>
    private static T? Change<T>(T? desired, T? actual)
        => desired is not null && !EqualityComparer<T?>.Default.Equals(desired, actual) ? desired : default;

    /// <summary>Asks the node for every setting in <paramref name="desired"/> that's different in <paramref name="actual"/>, all at once.</summary>
    private async Task PublishSettingsChangeRequested(Guid timerId, byte lane, NaeTimeNodeLaneSettings desired, NaeTimeNodeLaneSettings actual)
    {
        TimerLaneFrequency? frequency = Change(desired.Frequency, actual.Frequency);
        NaeTimeNodeLaneDetectionSettings? detection = Change(desired.Detection, actual.Detection);

        NaeTimeNodeLaneSettingsChangeRequested change = new(timerId, lane,
            Change(desired.IsEnabled, actual.IsEnabled),
            frequency is null ? null : new(frequency.BandId, frequency.FrequencyInMHz),
            Change(desired.EntryThreshold, actual.EntryThreshold),
            Change(desired.ExitThreshold, actual.ExitThreshold),
            Change(desired.PassColour, actual.PassColour),
            detection is null ? null : new(detection.IsAutomatic, detection.EntryPercent, detection.ExitPercent, detection.AcceptPercent, detection.TimingPercent,
                detection.MinimumPeakHeight, detection.PoweredMargin, detection.FlyingMovement, detection.MergeMilliseconds));

        if (change == new NaeTimeNodeLaneSettingsChangeRequested(timerId, lane, null, null, null, null, null, null))
        {
            return;
        }

        await _eventChannel.PublishAsync(change);
    }
}
