using NaeTime.Events.Integration.Models;
using System;
using System.Collections.Generic;
using System.Text;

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
