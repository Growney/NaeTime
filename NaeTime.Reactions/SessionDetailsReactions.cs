using NaeTime.Events.Domain;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Events.Integration.Models;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;
using SessionType = NaeTime.Events.Integration.Models.SessionType;

namespace NaeTime.Reactions;

/// <summary>
/// Publishes a session's details and lanes as integration events whenever they change, read from the session as it is after the
/// change, so consumers such as NaeTime Online can keep their own copy of the session without querying for it.
/// </summary>
internal class SessionDetailsReactions
{
    private readonly IEventChannel _eventChannel;
    private readonly ITimingQueryHandler _timingQueryHandler;

    public SessionDetailsReactions(IEventChannel eventChannel, ITimingQueryHandler timingQueryHandler)
    {
        _eventChannel = eventChannel;
        _timingQueryHandler = timingQueryHandler;
    }

    private Task When(OpenPracticeSessionScheduled scheduled) => PublishDetails(scheduled.SessionId);
    private Task When(OpenPracticeSessionRenamed renamed) => PublishDetails(renamed.Sessionid);
    private Task When(OpenPracticeSessionTrackChanged changed) => PublishDetails(changed.SessionId);
    private Task When(OpenPracticeSessionMinimumLapTimeSet set) => PublishDetails(set.SessionId);
    private Task When(OpenPracticeSessionMinimumLapTimeReset reset) => PublishDetails(reset.SessionId);
    private Task When(OpenPracticeSessionMaximumLapTimeSet set) => PublishDetails(set.SessionId);
    private Task When(OpenPracticeSessionMaximumLapTimeReset reset) => PublishDetails(reset.SessionId);

    private Task When(OpenPracticeSessionLaneConfigured configured) => PublishLanes(configured.SessionId, configured.Lane);
    private Task When(OpenPracticeSessionLaneVideoFrequencyTuned tuned) => PublishLanes(tuned.SessionId, tuned.Lane);
    private Task When(OpenPracticeSessionLaneStatusSet set) => PublishLanes(set.SessionId, set.Lane);
    private Task When(OpenPracticeSessionLanePilotSet set) => PublishLanes(set.SessionId, set.Lane);
    private Task When(OpenPracticeSessionLanePilotReset reset) => PublishLanes(reset.SessionId, reset.Lane);
    private Task When(OpenPracticeSessionLanePilotSwapped swapped) => PublishLanes(swapped.SessionId, swapped.Lane, swapped.SwappedWithLane);

    private Task When(OpenPracticeSessionPilotAdded added) => _eventChannel.PublishAsync(new SessionPilotAttended(added.SessionId, SessionType.OpenPractice, added.PilotId)).AsTask();
    private Task When(OpenPracticeSessionPilotRemoved removed) => _eventChannel.PublishAsync(new SessionPilotLeft(removed.SessionId, SessionType.OpenPractice, removed.PilotId)).AsTask();

    private async Task PublishDetails(Guid sessionId)
    {
        if (await _timingQueryHandler.GetByIdAsync(sessionId).ConfigureAwait(false) is OpenPracticeSession session)
        {
            await _eventChannel.PublishAsync(new SessionDetailsChanged(session.Id, SessionType.OpenPractice, session.Name, session.TrackId, session.MinimumLapTime, session.MaximumLapTime)).ConfigureAwait(false);
        }
    }

    private async Task PublishLanes(Guid sessionId, params byte[] lanes)
    {
        if (await _timingQueryHandler.GetByIdAsync(sessionId).ConfigureAwait(false) is not OpenPracticeSession session)
        {
            return;
        }
        foreach (OpenPracticeLane lane in session.Lanes.Where(x => lanes.Contains(x.Lane)))
        {
            await _eventChannel.PublishAsync(new SessionLaneChanged(session.Id, SessionType.OpenPractice, lane.Lane, lane.PilotId, lane.IsEnabled, lane.BandId, lane.FrequencyInMHz)).ConfigureAwait(false);
            if (lane.PilotId is Guid pilotId)
            {
                await _eventChannel.PublishAsync(new SessionPilotAttended(session.Id, SessionType.OpenPractice, pilotId)).ConfigureAwait(false);
            }
        }
    }
}
