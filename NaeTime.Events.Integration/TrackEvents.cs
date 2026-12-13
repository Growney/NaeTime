namespace NaeTime.Events.Integration;

/// <summary>
/// Raised when timers are added to or removed from a track.
/// </summary>
public record TrackTimersChanged(Guid TrackId);

/// <summary>
/// Raised when a track is designed or renamed. Carries the track's details as they are now.
/// </summary>
public record TrackDetailsChanged(Guid TrackId, string? Name);
