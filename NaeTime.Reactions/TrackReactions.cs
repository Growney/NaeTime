using NaeTime.Events.Domain;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;

namespace NaeTime.Reactions;

/// <summary>
/// Publishes changes to a track's details and timers as integration events.
/// </summary>
internal class TrackReactions
{
    private readonly IEventChannel _eventChannel;

    public TrackReactions(IEventChannel eventChannel)
    {
        _eventChannel = eventChannel;
    }

    private async Task When(TrackDesigned designed)
    {
        await _eventChannel.PublishAsync(new TrackDetailsChanged(designed.TrackId, designed.Name)).ConfigureAwait(false);
        await _eventChannel.PublishAsync(new TrackTimersChanged(designed.TrackId)).ConfigureAwait(false);
    }
    private Task When(TrackRenamed renamed)
        => _eventChannel.PublishAsync(new TrackDetailsChanged(renamed.TrackId, renamed.Name)).AsTask();
    private Task When(TrackDetectorAdded added)
        => _eventChannel.PublishAsync(new TrackTimersChanged(added.TrackId)).AsTask();
    private Task When(TrackDetectorRemoved removed)
        => _eventChannel.PublishAsync(new TrackTimersChanged(removed.TrackId)).AsTask();
}
