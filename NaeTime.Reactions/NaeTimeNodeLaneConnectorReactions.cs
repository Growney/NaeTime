using EventDbLite.Abstractions;
using NaeTime.Events.Domain;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Query.Abstractions.Models;
using NaeTime.Query.Abstractions.Projections;
using System;
using System.Collections.Generic;
using System.Text;

namespace NaeTime.Reactions;

public class NaeTimeNodeLaneConnectorReactions
{
    private readonly IEventChannel _eventChannel;
    private readonly IProjectionProvider _projectionProvider;

    private PulledAllStreamProjection<INaeTimeNodeProjection>? _nodeProjection;

    public NaeTimeNodeLaneConnectorReactions(IEventChannel eventChannel, IProjectionProvider projectionProvider)
    {
        _eventChannel = eventChannel ?? throw new ArgumentNullException(nameof(eventChannel));
        _projectionProvider = projectionProvider ?? throw new ArgumentNullException(nameof(projectionProvider));
    }

    private Task When(NaeTimeNodeLaneEnableRequested requested)
        => PublishStatusChangeRequested(requested.TimerId, requested.Lane, true);
    private Task When(NaeTimeNodeLaneDisableRequested requested)
        => PublishStatusChangeRequested(requested.TimerId, requested.Lane, false);
    private Task When(NaeTimeNodeLaneStatusMismatch mismatch)
        => PublishStatusChangeRequested(mismatch.TimerId, mismatch.Lane, mismatch.DesiredStatus);

    private Task When(NaeTimeNodeLaneFrequencyRequested requested)
        => PublishFrequencyChangeRequested(requested.TimerId, requested.Lane, requested.BandId, requested.FrequencyInMHz);
    private Task When(NaeTimeNodeLaneFrequencyMismatch mismatch)
        => PublishFrequencyChangeRequested(mismatch.TimerId, mismatch.Lane, mismatch.DesiredBandId, mismatch.DesiredFrequencyInMHz);

    private Task When(NaeTimeNodeLaneEntryThresholdRequested requested)
        => PublishEntryThresholdChangeRequested(requested.TimerId, requested.Lane, requested.Threshold);
    private Task When(NaeTimeNodeLaneEntryThresholdMismatch mismatch)
        => PublishEntryThresholdChangeRequested(mismatch.TimerId, mismatch.Lane, mismatch.DesiredThreshold);

    private Task When(NaeTimeNodeLaneExitThresholdRequested requested)
        => PublishExitThresholdChangeRequested(requested.TimerId, requested.Lane, requested.Threshold);
    private Task When(NaeTimeNodeLaneExitThresholdMismatch mismatch)
        => PublishExitThresholdChangeRequested(mismatch.TimerId, mismatch.Lane, mismatch.DesiredThreshold);

    private Task When(NaeTimeNodeLanePassColourRequested requested)
        => PublishPassColourChangeRequested(requested.TimerId, requested.Lane, requested.Colour);
    private Task When(NaeTimeNodeLanePassColourMismatch mismatch)
        => PublishPassColourChangeRequested(mismatch.TimerId, mismatch.Lane, mismatch.DesiredColour);

    private Task When(NaeTimeNodeAdcAttenuationRequested requested)
        => PublishAdcAttenuationChangeRequested(requested.TimerId, requested.Attenuation);
    private Task When(NaeTimeNodeAdcAttenuationMismatch mismatch)
        => PublishAdcAttenuationChangeRequested(mismatch.TimerId, mismatch.DesiredAttenuation);

    private Task When(NaeTimeNodeLaneDetectionRequested requested)
        => PublishDetectionChangeRequested(requested.TimerId, requested.Lane, requested.Settings);
    private Task When(NaeTimeNodeLaneDetectionMismatch mismatch)
        => PublishDetectionChangeRequested(mismatch.TimerId, mismatch.Lane, mismatch.Desired);

    private async Task When(NaeTimeNodeLaneLearningResetRequested requested)
    {
        await _eventChannel.PublishAsync(new NaeTimeNodeLaneDetectionResetRequested(requested.TimerId, requested.Lane));
    }

    private async Task PublishDetectionChangeRequested(Guid timerId, byte lane, NaeTimeNodeLaneDetectionSettings s)
    {
        await _eventChannel.PublishAsync(new NaeTimeNodeLaneDetectionChangeRequested(timerId, lane, s.IsAutomatic, s.EntryPercent, s.ExitPercent, s.AcceptPercent, s.TimingPercent, s.MinimumPeakHeight, s.PoweredMargin, s.FlyingMovement, s.MergeMilliseconds));
    }

    private async Task PublishAdcAttenuationChangeRequested(Guid timerId, byte attenuation)
    {
        await _eventChannel.PublishAsync(new NaeTimeNodeAdcAttenuationChangeRequested(timerId, attenuation));
    }

    private async Task PublishPassColourChangeRequested(Guid timerId, byte lane, uint colour)
    {
        await _eventChannel.PublishAsync(new NaeTimeNodeLanePassColourChangeRequested(timerId, lane, colour));
    }

    private async Task When(NaeTimeNodeConfigurationUnconfirmed unconfirmed)
    {
        await _eventChannel.PublishAsync(new NaeTimeNodeLaneConfigurationResyncRequested(unconfirmed.TimerId));
    }

    private Task When(NaeTimeNodeLaneEnabled enabled) => PublishLaneConfigured(enabled.TimerId, enabled.Lane);
    private Task When(NaeTimeNodeLaneDisabled disabled) => PublishLaneConfigured(disabled.TimerId, disabled.Lane);
    private Task When(NaeTimeNodeLaneFrequencyTuned tuned) => PublishLaneConfigured(tuned.TimerId, tuned.Lane);
    private Task When(NaeTimeNodeLaneEntryThresholdConfigured configured) => PublishLaneConfigured(configured.TimerId, configured.Lane);
    private Task When(NaeTimeNodeLaneExitThresholdConfigured configured) => PublishLaneConfigured(configured.TimerId, configured.Lane);

    private async Task PublishStatusChangeRequested(Guid timerId, byte lane, bool isEnabled)
    {
        await _eventChannel.PublishAsync(new NaeTimeNodeLaneStatusChangeRequested(timerId, lane, isEnabled));
    }
    private async Task PublishFrequencyChangeRequested(Guid timerId, byte lane, byte? bandId, int frequencyInMHz)
    {
        await _eventChannel.PublishAsync(new NaeTimeNodeLaneFrequencyChangeRequested(timerId, lane, bandId, frequencyInMHz));
    }
    private async Task PublishEntryThresholdChangeRequested(Guid timerId, byte lane, ushort threshold)
    {
        await _eventChannel.PublishAsync(new NaeTimeNodeLaneEntryThresholdChangeRequested(timerId, lane, threshold));
    }
    private async Task PublishExitThresholdChangeRequested(Guid timerId, byte lane, ushort threshold)
    {
        await _eventChannel.PublishAsync(new NaeTimeNodeLaneExitThresholdChangeRequested(timerId, lane, threshold));
    }

    private async Task PublishLaneConfigured(Guid timerId, byte lane)
    {
        _nodeProjection = await _projectionProvider.CloneOrPull(_nodeProjection);

        NaeTimeNodeLane? laneState = _nodeProjection.Object.GetNaeTimeNodeLane(timerId, lane);
        if (laneState is null)
        {
            return;
        }

        await _eventChannel.PublishAsync(new NaeTimeNodeLaneConfigured(
            timerId,
            lane,
            laneState.IsEnabled.Confirmed ?? false,
            laneState.BandId.Confirmed,
            laneState.FrequencyInMHz.Confirmed ?? 0,
            laneState.EntryThreshold.Confirmed ?? 0,
            laneState.ExitThreshold.Confirmed ?? 0));
    }
}
