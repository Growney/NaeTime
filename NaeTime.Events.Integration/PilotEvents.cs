namespace NaeTime.Events.Integration;

/// <summary>
/// Raised when a pilot is registered or their name, callsign or colour changes. Carries what's shown of the pilot; never their binding
/// phrase, which stays on the device.
/// </summary>
public record PilotDetailsChanged(Guid PilotId, string? Firstname, string? Lastname, string? Callsign, string? Colour);
