using NaeTime.Events.Integration.Models;
using NaeTime.Query.Abstractions.Models;
using SessionType = NaeTime.Events.Integration.Models.SessionType;

namespace NaeTime.Events.Integration;

public record LiveDetectionAssignedToSession(Guid SessionId, SessionType SessionType, Guid DetectionId);
public record LiveDetectionOccurredWithNoActiveSession(Guid DetectionId);
public record LiveDetectionAssignedToPilot(Guid SessionId, SessionType SessionType, Guid TrackId, Guid DetectionId, Guid PilotId);
public record PilotsMostRecentDetectionChanged(Guid SessionId, SessionType SessionType, Guid TrackId, Guid DetectionId, Guid PilotId, DateTime UtcTime);
public record PilotsMostRecentDetectionCleared(Guid SessionId, SessionType SessionType, Guid TrackId, Guid PilotId);
public record PilotsTimingChanged(Guid SessionId, SessionType SessionType, Guid TrackId, Guid PilotId);

/// <summary>
/// A pilot started a lap with a live detection at the lap gate: either no lap was in progress or the previous one ran over the maximum lap time.
/// </summary>
/// <param name="PilotName">The pilot's callsign, falling back to their first then last name.</param>
public record LiveLapStarted(Guid SessionId, SessionType SessionType, Guid TrackId, Guid DetectionId, Guid PilotId, string? PilotName);

/// <summary>
/// A pilot completed a lap with a live detection at the lap gate.
/// </summary>
/// <param name="PilotName">The pilot's callsign, falling back to their first then last name.</param>
/// <param name="Records">The pilot's consecutive lap records (personal bests) that this lap completed, ordered by lap count. Empty when it set none.</param>
public record LiveLapCompleted(Guid SessionId, SessionType SessionType, Guid TrackId, Guid DetectionId, Guid PilotId, string? PilotName, TimeSpan Duration, IReadOnlyList<LiveLapRecord> Records);

/// <summary>
/// A pilot's best time over <paramref name="LapCount"/> consecutive laps.
/// </summary>
/// <param name="IsSessionRecord">True when no other pilot in the session has a faster time over the same number of laps.</param>
public record LiveLapRecord(uint LapCount, TimeSpan Record, bool IsSessionRecord);

/// <summary>
/// A pilot's own minimum lap time in the session was set, or reset (<paramref name="MinimumLapTime"/> null) so the session's applies.
/// </summary>
public record PilotMinimumLapTimeChanged(Guid SessionId, SessionType SessionType, Guid PilotId, TimeSpan? MinimumLapTime);

/// <summary>
/// A pilot's own maximum lap time in the session was set, or reset (<paramref name="MaximumLapTime"/> null) so the session's applies.
/// </summary>
public record PilotMaximumLapTimeChanged(Guid SessionId, SessionType SessionType, Guid PilotId, TimeSpan? MaximumLapTime);

// What changed in a pilot's timing in a session, worked out by comparing their timing before and after a change (see
// PilotTimingChanges). Applying them in order to the pilot's earlier timing gives their timing now, so a consumer can keep its own copy.
// TrackId is the session's track the timing is on.

/// <summary>A detection was added to the pilot's timing in the session.</summary>
public record PilotDetectionRecorded(Guid SessionId, SessionType SessionType, Guid TrackId, Guid PilotId, Detection Detection);

/// <summary>One of the pilot's detections changed: it was moved, or marked valid or invalid.</summary>
public record PilotDetectionChanged(Guid SessionId, SessionType SessionType, Guid TrackId, Guid PilotId, Detection Detection);

/// <summary>A detection is no longer part of the pilot's timing in the session, such as when it was given to another pilot or session.</summary>
public record PilotDetectionRemoved(Guid SessionId, SessionType SessionType, Guid TrackId, Guid PilotId, Guid DetectionId);

/// <summary>A lap, identified by the detections it starts and ends on.</summary>
public record TimedLap(Guid StartDetectionId, Guid EndDetectionId, TimeSpan Duration, IReadOnlyList<OpenPracticeSplit>? Splits);

/// <summary>The pilot completed a lap, or one was found between their detections after a change.</summary>
public record PilotLapRecorded(Guid SessionId, SessionType SessionType, Guid TrackId, Guid PilotId, TimedLap Lap);

/// <summary>One of the pilot's laps changed time or splits, such as when a split detection was moved.</summary>
public record PilotLapChanged(Guid SessionId, SessionType SessionType, Guid TrackId, Guid PilotId, TimedLap Lap);

/// <summary>A lap is no longer one of the pilot's, such as when a detection it starts or ends on was invalidated.</summary>
public record PilotLapRemoved(Guid SessionId, SessionType SessionType, Guid TrackId, Guid PilotId, Guid StartDetectionId, Guid EndDetectionId);

/// <summary>
/// The pilot's timing moments from <paramref name="From"/> on are now <paramref name="Moments"/>. Moments are in time order, so a new
/// lap only changes the end of the list.
/// </summary>
public record PilotTimingMomentsChanged(Guid SessionId, SessionType SessionType, Guid TrackId, Guid PilotId, int From, IReadOnlyList<TimingMoment> Moments);
