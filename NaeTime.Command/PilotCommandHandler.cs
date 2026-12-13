using EventDbLite.Abstractions;
using EventDbLite.Exceptions;
using NaeTime.Command.Abstractions;
using NaeTime.Command.Aggregates;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;
using Pilot = NaeTime.Command.Aggregates.Pilot;

namespace NaeTime.Command;
public class PilotCommandHandler(IAggregateRepository repository, IPilotQueryHandler pilotQueryHandler) : IPilotCommandHandler
{
    private readonly IAggregateRepository _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    private readonly IPilotQueryHandler _pilotQueryHandler = pilotQueryHandler ?? throw new ArgumentNullException(nameof(pilotQueryHandler));

    public Task ChangePilotBindingPhrase(Guid id, string bindingPhrase) => ConcurrencyException.Retry(async () =>
    {
        Pilot? pilot = await _repository.Get<Pilot, Guid>(id).ConfigureAwait(false) ?? throw new ArgumentException($"Pilot with ID {id} does not exist.", nameof(id));
        pilot.ChangeBindingPhrase(bindingPhrase);
        await _repository.Save<Pilot, Guid>(pilot).ConfigureAwait(false);
    });

    public Task RemovePilotBindingPhrase(Guid id) => ConcurrencyException.Retry(async () =>
    {
        Pilot? pilot = await _repository.Get<Pilot, Guid>(id).ConfigureAwait(false) ?? throw new ArgumentException($"Pilot with ID {id} does not exist.", nameof(id));
        pilot.RemoveBindingPhrase();
        await _repository.Save<Pilot, Guid>(pilot).ConfigureAwait(false);
    });

    public Task ChangePilotCallsign(Guid id, string? callSign) => ConcurrencyException.Retry(async () =>
    {
        Pilot? pilot = await _repository.Get<Pilot, Guid>(id).ConfigureAwait(false) ?? throw new ArgumentException($"Pilot with ID {id} does not exist.", nameof(id));
        pilot.ChangeCallsign(callSign);
        await _repository.Save<Pilot, Guid>(pilot).ConfigureAwait(false);
    });

    public async Task CreatePilot(Guid id, string? firstName, string? lastName, string? callSign, string? bindingPhrase, string? colour = null, string? email = null)
    {
        string? normalisedEmail = PilotEmail.Normalise(email);
        await EnsureEmailUnused(id, normalisedEmail).ConfigureAwait(false);
        await ConcurrencyException.Retry(async () =>
        {
            Pilot pilot = _repository.CreateNew<Pilot>(() => new Pilot(id));
            Apply(pilot, firstName, lastName, callSign, bindingPhrase, colour);
            if (normalisedEmail != null)
            {
                pilot.ChangeEmail(normalisedEmail);
            }
            await _repository.Save<Pilot, Guid>(pilot).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    public async Task ChangePilotEmail(Guid id, string? email)
    {
        string? normalised = PilotEmail.Normalise(email);
        await EnsureEmailUnused(id, normalised).ConfigureAwait(false);
        await ConcurrencyException.Retry(async () =>
        {
            Pilot? pilot = await _repository.Get<Pilot, Guid>(id).ConfigureAwait(false) ?? throw new ArgumentException($"Pilot with ID {id} does not exist.", nameof(id));
            pilot.ChangeEmail(normalised);
            await _repository.Save<Pilot, Guid>(pilot).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    public async Task LinkOnlinePilot(Guid id, Guid? onlinePilotId)
    {
        if (onlinePilotId is Guid online
            && (await _pilotQueryHandler.GetAllPilots().ConfigureAwait(false)).FirstOrDefault(x => x.Id != id && x.OnlinePilotId == online) is Query.Abstractions.Models.Pilot other)
        {
            throw new InvalidOperationException($"{other.Callsign ?? other.Firstname ?? "Another pilot"} is already matched to that NaeTime Online pilot.");
        }
        await ConcurrencyException.Retry(async () =>
        {
            Pilot? pilot = await _repository.Get<Pilot, Guid>(id).ConfigureAwait(false) ?? throw new ArgumentException($"Pilot with ID {id} does not exist.", nameof(id));
            pilot.LinkOnlinePilot(onlinePilotId);
            await _repository.Save<Pilot, Guid>(pilot).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    /// <summary>An email address identifies one pilot, so another pilot here can't have it.</summary>
    private async Task EnsureEmailUnused(Guid pilotId, string? email)
    {
        if (email == null)
        {
            return;
        }
        Query.Abstractions.Models.Pilot? other = (await _pilotQueryHandler.GetAllPilots().ConfigureAwait(false)).FirstOrDefault(x => x.Id != pilotId && x.Email == email);
        if (other != null)
        {
            throw new ArgumentException($"{other.Callsign ?? other.Firstname ?? "Another pilot"} already has the email address {email}.", nameof(email));
        }
    }

    private static void Apply(Pilot pilot, string? firstName, string? lastName, string? callSign, string? bindingPhrase, string? colour)
    {
        if (!string.IsNullOrEmpty(firstName) || !string.IsNullOrEmpty(lastName))
        {
            pilot.RenamePilot(firstName, lastName);
        }
        if (!string.IsNullOrEmpty(callSign))
        {
            pilot.ChangeCallsign(callSign);
        }
        if (!string.IsNullOrEmpty(bindingPhrase))
        {
            pilot.ChangeBindingPhrase(bindingPhrase);
        }
        if (!string.IsNullOrWhiteSpace(colour))
        {
            pilot.ChangeColour(colour);
        }
    }

    public Task ChangePilotColour(Guid id, string? colour) => ConcurrencyException.Retry(async () =>
    {
        Pilot? pilot = await _repository.Get<Pilot, Guid>(id).ConfigureAwait(false) ?? throw new ArgumentException($"Pilot with ID {id} does not exist.", nameof(id));
        pilot.ChangeColour(colour);
        await _repository.Save<Pilot, Guid>(pilot).ConfigureAwait(false);
    });

    public Task RenamePilot(Guid id, string? firstName, string? lastName) => ConcurrencyException.Retry(async () =>
    {
        Pilot? pilot = await _repository.Get<Pilot, Guid>(id).ConfigureAwait(false) ?? throw new ArgumentException($"Pilot with ID {id} does not exist.", nameof(id));
        pilot.RenamePilot(firstName, lastName);
        await _repository.Save<Pilot, Guid>(pilot).ConfigureAwait(false);

    });
}
