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

public class ImmersionRCLapRFLaneConnectorReactions
{
    private readonly IEventChannel _eventChannel;
    private readonly IProjectionProvider _projectionProvider;

    private PulledAllStreamProjection<IImmersionRCProjection>? _lapRFProjection;

    public ImmersionRCLapRFLaneConnectorReactions(IEventChannel eventChannel, IProjectionProvider projectionProvider)
    {
        _eventChannel = eventChannel ?? throw new ArgumentNullException(nameof(eventChannel));
        _projectionProvider = projectionProvider ?? throw new ArgumentNullException(nameof(projectionProvider));
    }

    private Task When(ImmersionRCLapRFLaneEnableRequested requested)
        => PublishStatusChangeRequested(requested.TimerId, requested.Lane, true);
    private Task When(ImmersionRCLapRFLaneDisableRequested requested)
        => PublishStatusChangeRequested(requested.TimerId, requested.Lane, false);
    private Task When(ImmersionRCLapRFLaneStatusMismatch mismatch)
        => PublishStatusChangeRequested(mismatch.TimerId, mismatch.Lane, mismatch.DesiredStatus);

    private Task When(ImmersionRCLapRFLaneFrequencyRequested requested)
        => PublishFrequencyChangeRequested(requested.TimerId, requested.Lane, requested.BandId, requested.FrequencyInMHz);
    private Task When(ImmersionRCLapRFLaneFrequencyMismatch mismatch)
        => PublishFrequencyChangeRequested(mismatch.TimerId, mismatch.Lane, mismatch.DesiredBandId, mismatch.DesiredFrequencyInMHz);

    private Task When(ImmersionRCLapRFLaneThresholdRequested requested)
        => PublishThresholdChangeRequested(requested.TimerId, requested.Lane, requested.Threshold);
    private Task When(ImmersionRCLapRFLaneThresholdMismatch mismatch)
        => PublishThresholdChangeRequested(mismatch.TimerId, mismatch.Lane, mismatch.DesiredThreshold);

    private Task When(ImmersionRCLapRFLaneGainRequested requested)
        => PublishGainChangeRequested(requested.TimerId, requested.Lane, requested.Gain);
    private Task When(ImmersionRCLapRFLaneGainMismatch mismatch)
        => PublishGainChangeRequested(mismatch.TimerId, mismatch.Lane, mismatch.DesiredGain);

    private async Task When(ImmersionRCLapRFConfigurationUnconfirmed unconfirmed)
    {
        await _eventChannel.PublishAsync(new ImmersionRCLapRFLaneConfigurationResyncRequested(unconfirmed.TimerId));
    }

    private Task When(ImmersionRCLapRFLaneEnabled enabled) => PublishLaneConfigured(enabled.TimerId, enabled.Lane);
    private Task When(ImmersionRCLapRFLaneDisabled disabled) => PublishLaneConfigured(disabled.TimerId, disabled.Lane);
    private Task When(ImmersionRCLapRFLaneFrequencyTuned tuned) => PublishLaneConfigured(tuned.TimerId, tuned.Lane);
    private Task When(ImmersionRCLapRFLaneThresholdConfigured configured) => PublishLaneConfigured(configured.TimerId, configured.Lane);
    private Task When(ImmersionRCLapRFLaneGainConfigured configured) => PublishLaneConfigured(configured.TimerId, configured.Lane);

    private async Task PublishStatusChangeRequested(Guid timerId, byte lane, bool isEnabled)
    {
        await _eventChannel.PublishAsync(new ImmersionRCLapRFLaneStatusChangeRequested(timerId, lane, isEnabled));
    }
    private async Task PublishFrequencyChangeRequested(Guid timerId, byte lane, byte? bandId, int frequencyInMHz)
    {
        await _eventChannel.PublishAsync(new ImmersionRCLapRFLaneFrequencyChangeRequested(timerId, lane, bandId, frequencyInMHz));
    }
    private async Task PublishThresholdChangeRequested(Guid timerId, byte lane, float threshold)
    {
        await _eventChannel.PublishAsync(new ImmersionRCLapRFLaneThresholdChangeRequested(timerId, lane, threshold));
    }
    private async Task PublishGainChangeRequested(Guid timerId, byte lane, ushort gain)
    {
        await _eventChannel.PublishAsync(new ImmersionRCLapRFLaneGainChangeRequested(timerId, lane, gain));
    }

    private async Task PublishLaneConfigured(Guid timerId, byte lane)
    {
        _lapRFProjection = await _projectionProvider.CloneOrPull(_lapRFProjection);

        ImmersionRCLapRFLane? laneState = _lapRFProjection.Object.GetImmersionRCLapRFLane(timerId, lane);
        if (laneState is null)
        {
            return;
        }

        await _eventChannel.PublishAsync(new ImmersionRCLapRFLaneConfigured(
            timerId,
            lane,
            laneState.IsEnabled.Confirmed,
            laneState.BandId.Confirmed,
            laneState.FrequencyInMHz.Confirmed ?? 0,
            laneState.Threshold.Confirmed ?? 0f,
            laneState.Gain.Confirmed ?? 0));
    }
}
