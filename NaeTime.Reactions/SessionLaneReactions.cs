using NaeTime.Events.Domain;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Events.Integration.Models;

namespace NaeTime.Reactions;

/// <summary>
/// Publishes session lane pilot domain events as integration events.
/// </summary>
internal class SessionLaneReactions
{
    private readonly IEventChannel _eventChannel;

    public SessionLaneReactions(IEventChannel eventChannel)
    {
        _eventChannel = eventChannel;
    }

    private Task When(OpenPracticeSessionLanePilotSet set)
        => _eventChannel.PublishAsync(new SessionLanePilotChanged(set.SessionId, SessionType.OpenPractice, set.Lane, set.PilotId)).AsTask();
    private Task When(OpenPracticeSessionLanePilotReset reset)
        => _eventChannel.PublishAsync(new SessionLanePilotChanged(reset.SessionId, SessionType.OpenPractice, reset.Lane, null)).AsTask();
    private Task When(OpenPracticeSessionLanePilotSwapped swapped)
        => _eventChannel.PublishAsync(new SessionLanePilotChanged(swapped.SessionId, SessionType.OpenPractice, swapped.Lane, swapped.PilotId)).AsTask();

    private Task When(OpenPracticeSessionLaneConfigured configured)
        => _eventChannel.PublishAsync(new SessionLaneChanged(configured.SessionId, SessionType.OpenPractice, configured.Lane)).AsTask();
    private Task When(OpenPracticeSessionLaneStatusSet status)
        => _eventChannel.PublishAsync(new SessionLaneChanged(status.SessionId, SessionType.OpenPractice, status.Lane)).AsTask();
}
