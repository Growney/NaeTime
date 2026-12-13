namespace NaeTime.Events.Integration;

/// <summary>
/// Raised when a pilot is registered, their name, callsign or colour changes, or they're matched to a NaeTime Online pilot. Carries
/// what's shown of the pilot and the id of the online pilot they're matched to; never their email address or binding phrase, which
/// stay on the device.
/// </summary>
/// <param name="OnlinePilotId">The NaeTime Online pilot they were matched to by email address, if they have been.</param>
public record PilotDetailsChanged(Guid PilotId, string? Firstname, string? Lastname, string? Callsign, string? Colour, Guid? OnlinePilotId = null);
