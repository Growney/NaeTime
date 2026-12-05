using NaeTime.Events.Domain;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Events.Integration.Models;

namespace NaeTime.Reactions;

/// <summary>
/// Publishes timer connection and lane status domain events as integration events.
/// </summary>
internal class TimerStatusReactions
{
    private readonly IEventChannel _eventChannel;

    public TimerStatusReactions(IEventChannel eventChannel)
    {
        _eventChannel = eventChannel;
    }

    private Task When(TimerConnected connected)
        => _eventChannel.PublishAsync(new TimerConnectionStatusChanged(connected.TimerId, true)).AsTask();
    private Task When(TimerDisconnected disconnected)
        => _eventChannel.PublishAsync(new TimerConnectionStatusChanged(disconnected.TimerId, false)).AsTask();

    private Task When(TimerLanePending pending)
        => _eventChannel.PublishAsync(new TimerLaneStatusChanged(pending.TimerId, pending.LaneId, TimerLaneStatus.Pending)).AsTask();
    private Task When(TimerLaneConfirmed confirmed)
        => _eventChannel.PublishAsync(new TimerLaneStatusChanged(confirmed.TimerId, confirmed.LaneId, TimerLaneStatus.Confirmed)).AsTask();
    private Task When(TimerLaneMismatch mismatch)
        => _eventChannel.PublishAsync(new TimerLaneStatusChanged(mismatch.TimerId, mismatch.LaneId, TimerLaneStatus.Mismatched)).AsTask();
}
