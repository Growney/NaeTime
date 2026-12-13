using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Online.Web.Domain;

// NaeTime Online's record of a linked client session's timing. The device sends the integration events its reactions publish about
// the session; these are what NaeTime Online recorded from them, raised only when something actually changed.

/// <summary>A pilot's details as shown with results.</summary>
/// <param name="OnlinePilotId">
/// The NaeTime Online pilot the device matched them to (by email address, on the device), which makes these their results; null for
/// pilots it hasn't matched.
/// </param>
public record LinkedPilot(Guid Id, string? Firstname, string? Lastname, string? Callsign, string? Colour, Guid? OnlinePilotId = null);

public record LinkedLane(byte Lane, Guid? PilotId, bool IsEnabled, byte? BandId, int FrequencyInMHz);

/// <summary>One of a pilot's laps, by the detections that start and end it.</summary>
public record LinkedLap(Guid StartDetectionId, Guid EndDetectionId, TimeSpan Duration, IReadOnlyList<OpenPracticeSplit>? Splits)
{
    public bool IsSameAs(LinkedLap lap) => lap.Duration == Duration && (lap.Splits ?? []).SequenceEqual(Splits ?? []);
}

/// <summary>Timing started being synced for a link.</summary>
public record LinkedSessionStarted(Guid LinkId, Guid ClientSessionId);
public record LinkedSessionDetailsChanged(Guid LinkId, string Name, Guid TrackId, TimeSpan? MinimumLapTime, TimeSpan? MaximumLapTime);
/// <summary>The device's details for one of its tracks: the session's, or one it may move to.</summary>
public record LinkedTrackDetailsChanged(Guid LinkId, Guid TrackId, string? Name);
/// <summary>The session became the device's active session, so it's being flown now.</summary>
public record LinkedSessionActivated(Guid LinkId);
public record LinkedSessionDeactivated(Guid LinkId);
public record LinkedSessionLaneChanged(Guid LinkId, LinkedLane Lane);
public record LinkedSessionLaneRemoved(Guid LinkId, byte Lane);
public record LinkedSessionPilotAttended(Guid LinkId, Guid PilotId);
public record LinkedSessionPilotLeft(Guid LinkId, Guid PilotId);
public record LinkedPilotDetailsChanged(Guid LinkId, LinkedPilot Pilot);
/// <summary>A race was set up, or its progress or result changed.</summary>
public record LinkedRaceChanged(Guid LinkId, OpenPracticeRace Race);
public record LinkedRaceRemoved(Guid LinkId, Guid RaceId);
/// <summary>The device synced timing for the link. Recorded at most every <see cref="LinkedSession.SyncMarkerInterval"/>.</summary>
public record LinkedSessionSynced(Guid LinkId, DateTime SyncedUtc);
/// <summary>
/// NaeTime Online has applied the device's events for the link up to <paramref name="NextSequence"/> in <paramref name="Epoch"/>: the
/// sync the device started with its last snapshot.
/// </summary>
public record LinkedSyncPositionChanged(Guid LinkId, Guid Epoch, long NextSequence);

/// <summary>Timing started being synced for a pilot in a link.</summary>
public record LinkedPilotTimingStarted(Guid LinkId, Guid PilotId);
public record LinkedDetectionRecorded(Guid LinkId, Guid PilotId, Detection Detection);
/// <summary>A detection was changed on the device: moved, or marked valid or invalid.</summary>
public record LinkedDetectionChanged(Guid LinkId, Guid PilotId, Detection Detection);
public record LinkedDetectionRemoved(Guid LinkId, Guid PilotId, Guid DetectionId);
public record LinkedLapRecorded(Guid LinkId, Guid PilotId, LinkedLap Lap);
/// <summary>A lap's time or splits changed, such as when a split detection was moved.</summary>
public record LinkedLapChanged(Guid LinkId, Guid PilotId, LinkedLap Lap);
public record LinkedLapRemoved(Guid LinkId, Guid PilotId, Guid StartDetectionId, Guid EndDetectionId);
/// <summary>
/// The pilot's timing moments from <paramref name="From"/> on were replaced by <paramref name="Moments"/>. Moments are in time order,
/// so new laps only replace the end of the list.
/// </summary>
public record LinkedTimingMomentsChanged(Guid LinkId, Guid PilotId, int From, IReadOnlyList<TimingMoment> Moments);
public record LinkedLastLapGateDetectionChanged(Guid LinkId, Guid PilotId, Guid? DetectionId);
/// <summary>The pilot's timing was cleared, as the device's snapshot of the session has none for them.</summary>
public record LinkedPilotTimingCleared(Guid LinkId, Guid PilotId);
