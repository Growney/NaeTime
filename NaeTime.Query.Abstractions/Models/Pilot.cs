namespace NaeTime.Query.Abstractions.Models;
/// <param name="Email">Matches the pilot to their NaeTime Online pilot; normalised as <see cref="PilotEmail"/> says. Stays on this device.</param>
/// <param name="OnlinePilotId">The NaeTime Online pilot they were matched to by <paramref name="Email"/>, which is what's synced.</param>
public record Pilot(Guid Id, string? Firstname, string? Lastname, string? Callsign, bool HasBindingPhrase, string? Colour = null, string? Email = null, Guid? OnlinePilotId = null);
