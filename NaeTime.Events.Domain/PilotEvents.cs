namespace NaeTime.Events.Domain;

public record PilotBindingPhraseChanged(Guid PilotId, byte[] BindingPhrase);
public record PilotBindingPhraseRemoved(Guid PilotId);
public record PilotCallsignAssigned(Guid PilotId, string? CallSign);
public record PilotRegistered(Guid PilotId);
public record PilotRenamed(Guid PilotId, string? Firstname, string? Lastname);
public record PilotColourChanged(Guid PilotId, string? Colour);
