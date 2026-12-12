using NaeTime.Events.Domain;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;

namespace NaeTime.Reactions;

/// <summary>
/// Publishes changes to the timers on a track as integration events.
/// </summary>
internal class TrackReactions
{
    private readonly IEventChannel _eventChannel;

    public TrackReactions(IEventChannel eventChannel)
    {
        _eventChannel = eventChannel;
    }

    private Task When(TrackDesigned designed)
        => _eventChannel.PublishAsync(new TrackTimersChanged(designed.TrackId)).AsTask();
    private Task When(TrackDetectorAdded added)
        => _eventChannel.PublishAsync(new TrackTimersChanged(added.TrackId)).AsTask();
    private Task When(TrackDetectorRemoved removed)
        => _eventChannel.PublishAsync(new TrackTimersChanged(removed.TrackId)).AsTask();
}
