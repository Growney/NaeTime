namespace NaeTime.Events.Domain;

public record OpenPracticeSessionLaneConfigured(Guid SessionId, byte Lane, byte? BandId, int FrequencyInMHz);
public record OpenPracticeSessionLanePilotSet(Guid SessionId, byte Lane, Guid PilotId);
public record OpenPracticeSessionLanePilotReset(Guid SessionId, byte Lane);
/// <summary>
/// Raised on each lane involved in a pilot swap. <paramref name="PilotId"/> is the pilot now in <paramref name="Lane"/> (null when the lane is now empty)
/// and <paramref name="SwappedWithLane"/> is the other lane in the swap.
/// </summary>
public record OpenPracticeSessionLanePilotSwapped(Guid SessionId, byte Lane, Guid? PilotId, byte SwappedWithLane);
public record OpenPracticeSessionLaneVideoFrequencyTuned(Guid SessionId, byte Lane, byte? BandId, int FrequencyInMHz);
public record OpenPracticeSessionLaneStatusSet(Guid SessionId, byte Lane, bool IsEnabled);

public record OpenPracticeSessionLaneCloned(Guid SessionId, byte Lane);
public record OpenPracticeSessionLaneCloneCreated(Guid SessionId, Guid OldSessionId, byte Lane);