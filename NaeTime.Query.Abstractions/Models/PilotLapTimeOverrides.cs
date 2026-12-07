namespace NaeTime.Query.Abstractions.Models;

/// <summary>
/// A pilot's own lap time limits in a session, which replace the session's; null where they use the session's.
/// </summary>
public record PilotLapTimeOverrides(Guid PilotId, TimeSpan? MinimumLapTime, TimeSpan? MaximumLapTime);
