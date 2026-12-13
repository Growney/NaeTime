namespace NaeTime.Events.Domain;

public record PilotBindingPhraseChanged(Guid PilotId, byte[] BindingPhrase);
public record PilotBindingPhraseRemoved(Guid PilotId);
public record PilotCallsignAssigned(Guid PilotId, string? CallSign);
public record PilotRegistered(Guid PilotId);
public record PilotRenamed(Guid PilotId, string? Firstname, string? Lastname);
public record PilotColourChanged(Guid PilotId, string? Colour);
/// <summary>
/// The pilot's email address changed; null when removed. It stays on this device, where it's used to match the pilot to their NaeTime
/// Online pilot.
/// </summary>
public record PilotEmailChanged(Guid PilotId, string? Email);
/// <summary>
/// The pilot was matched (by email address) to a pilot in NaeTime Online, whose id is synced in place of the email; null when the match
/// no longer holds, such as when the email address changed.
/// </summary>
public record PilotOnlinePilotChanged(Guid PilotId, Guid? OnlinePilotId);
