namespace NaeTime.Command.Abstractions;
public interface IPilotCommandHandler
{
    /// <param name="email">Matches the pilot to their NaeTime Online pilot; it isn't synced. Refused if another pilot has it.</param>
    public Task CreatePilot(Guid id, string? firstName, string? lastName, string? callSign, string? bindingPhrase, string? colour = null, string? email = null);
    /// <summary>
    /// Changes the email address the pilot is matched to their NaeTime Online pilot by; null or blank removes it. Refused if another
    /// pilot has it. Drops the pilot's current match, until they're matched by the new address.
    /// </summary>
    public Task ChangePilotEmail(Guid id, string? email);
    /// <summary>
    /// Records the NaeTime Online pilot the pilot was matched to, whose id is synced in place of their email; null drops the match.
    /// Refused if another pilot here is matched to them.
    /// </summary>
    public Task LinkOnlinePilot(Guid id, Guid? onlinePilotId);
    public Task RenamePilot(Guid id, string? firstName, string? lastName);
    public Task ChangePilotCallsign(Guid id, string? callSign);
    public Task ChangePilotBindingPhrase(Guid id, string bindingPhrase);
    public Task RemovePilotBindingPhrase(Guid id);
    public Task ChangePilotColour(Guid id, string? colour);
}
