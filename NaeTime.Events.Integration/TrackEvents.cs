namespace NaeTime.Events.Integration;

/// <summary>
/// Raised when timers are added to or removed from a track.
/// </summary>
public record TrackTimersChanged(Guid TrackId);
