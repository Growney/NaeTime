using NaeTime.Events.Integration.Models;

namespace NaeTime.Events.Integration;

/// <summary>
/// Raised when the pilot assigned to a session lane changes. <paramref name="PilotId"/> is null when the lane pilot is reset.
/// </summary>
public record SessionLanePilotChanged(Guid SessionId, SessionType SessionType, byte Lane, Guid? PilotId);

/// <summary>
/// Raised when a session lane is added (such as when a timer on its track reports more lanes) or is enabled or disabled.
/// </summary>
public record SessionLaneChanged(Guid SessionId, SessionType SessionType, byte Lane);

/// <summary>
/// Raised when a session becomes the active session.
/// </summary>
public record SessionActivated(Guid SessionId, SessionType SessionType);

/// <summary>
/// Raised when a session stops being the active session.
/// </summary>
public record SessionDeactivated(Guid SessionId, SessionType SessionType);

/// <summary>
/// Raised when a session is moved to a different track.
/// </summary>
public record SessionTrackChanged(Guid SessionId, SessionType SessionType, Guid TrackId);

/// <summary>
/// Raised when a session is scheduled, or its name, track or lap time limits change. Carries the session's details as they are now.
/// </summary>
public record SessionDetailsChanged(Guid SessionId, SessionType SessionType, string Name, Guid TrackId, TimeSpan? MinimumLapTime, TimeSpan? MaximumLapTime);

/// <summary>
/// Raised when anything about a session lane changes: its pilot, channel or whether it's enabled. Carries the lane as it is now.
/// </summary>
public record SessionLaneChanged(Guid SessionId, SessionType SessionType, byte Lane, Guid? PilotId, bool IsEnabled, byte? BandId, int FrequencyInMHz);

/// <summary>
/// Raised when a pilot is put on one of a session's lanes, so they're attending the session. Raised each time, even if they already were.
/// </summary>
public record SessionPilotAttended(Guid SessionId, SessionType SessionType, Guid PilotId);
