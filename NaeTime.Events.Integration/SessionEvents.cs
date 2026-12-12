using NaeTime.Events.Integration.Models;

namespace NaeTime.Events.Integration;

/// <summary>
/// Raised when the pilot assigned to a session lane changes. <paramref name="PilotId"/> is null when the lane pilot is reset.
/// </summary>
public record SessionLanePilotChanged(Guid SessionId, SessionType SessionType, byte Lane, Guid? PilotId);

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
