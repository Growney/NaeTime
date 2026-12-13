namespace NaeTime.Events.Domain;
public record OpenPracticeSessionActivated(Guid SessionId);
public record OpenPracticeSessionDeactivated(Guid SessionId);
public record OpenPracticeSessionScheduled(Guid SessionId, string Name, Guid TrackId, TimeSpan? MinimumLapTime, TimeSpan? MaximumLapTime);
public record OpenPracticeSessionRenamed(Guid Sessionid, string Name);

public record OpenPracticeSessionTrackChanged(Guid SessionId,Guid OldTrackId, Guid NewTrackId);

public record OpenPracticeSessionMinimumLapTimeReset(Guid SessionId);
public record OpenPracticeSessionMinimumLapTimeSet(Guid SessionId, TimeSpan MinimumLapTime);
public record OpenPracticeSessionMaximumLapTimeReset(Guid SessionId);
public record OpenPracticeSessionMaximumLapTimeSet(Guid SessionId, TimeSpan MaximumLapTime);

public record OpenPracticeSessionCloned(Guid SessionId, Guid NewSessionId, string Name, Guid? TrackOverride);
public record OpenPracticeSessionCloneCreated(Guid SessionId, Guid NewSessionId, string Name);

/// <summary>
/// A pilot was added to the session without being put on a lane: by the marshal, or because they signed up for it in NaeTime Online.
/// They're attending it, as a pilot put on a lane is.
/// </summary>
public record OpenPracticeSessionPilotAdded(Guid SessionId, Guid PilotId);
/// <summary>A pilot was taken out of the session. Only pilots who aren't on a lane and have no timing in it can be.</summary>
public record OpenPracticeSessionPilotRemoved(Guid SessionId, Guid PilotId);
