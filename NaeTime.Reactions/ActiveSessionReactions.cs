using NaeTime.Events.Domain;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Events.Integration.Models;

namespace NaeTime.Reactions;

/// <summary>
/// Publishes session activation and session track domain events as integration events so clients can track the active session.
/// </summary>
internal class ActiveSessionReactions
{
    private readonly IEventChannel _eventChannel;

    public ActiveSessionReactions(IEventChannel eventChannel)
    {
        _eventChannel = eventChannel;
    }

    private Task When(OpenPracticeSessionActivated activated)
        => _eventChannel.PublishAsync(new SessionActivated(activated.SessionId, SessionType.OpenPractice)).AsTask();
    private Task When(OpenPracticeSessionDeactivated deactivated)
        => _eventChannel.PublishAsync(new SessionDeactivated(deactivated.SessionId, SessionType.OpenPractice)).AsTask();
    private Task When(OpenPracticeSessionTrackChanged changed)
        => _eventChannel.PublishAsync(new SessionTrackChanged(changed.SessionId, SessionType.OpenPractice, changed.NewTrackId)).AsTask();
}
