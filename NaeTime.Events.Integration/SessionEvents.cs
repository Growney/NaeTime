using NaeTime.Events.Integration.Models;

namespace NaeTime.Events.Integration;

/// <summary>
/// Raised when the pilot assigned to a session lane changes. <paramref name="PilotId"/> is null when the lane pilot is reset.
/// </summary>
public record SessionLanePilotChanged(Guid SessionId, SessionType SessionType, byte Lane, Guid? PilotId);
