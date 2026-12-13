using NaeTime.Events.Domain;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Reactions;

/// <summary>
/// Publishes a pilot's details (with the NaeTime Online pilot they're matched to) as an integration event whenever they change, read
/// from the pilot as they are after the change. Email and binding phrase changes aren't published: they never leave the device.
/// </summary>
internal class PilotDetailsReactions
{
    private readonly IEventChannel _eventChannel;
    private readonly IPilotQueryHandler _pilotQueryHandler;

    public PilotDetailsReactions(IEventChannel eventChannel, IPilotQueryHandler pilotQueryHandler)
    {
        _eventChannel = eventChannel;
        _pilotQueryHandler = pilotQueryHandler;
    }

    private Task When(PilotRegistered registered) => Publish(registered.PilotId);
    private Task When(PilotRenamed renamed) => Publish(renamed.PilotId);
    private Task When(PilotCallsignAssigned assigned) => Publish(assigned.PilotId);
    private Task When(PilotColourChanged changed) => Publish(changed.PilotId);
    private Task When(PilotOnlinePilotChanged changed) => Publish(changed.PilotId);

    private async Task Publish(Guid pilotId)
    {
        if (await _pilotQueryHandler.GetPilotById(pilotId).ConfigureAwait(false) is Pilot pilot)
        {
            await _eventChannel.PublishAsync(new PilotDetailsChanged(pilot.Id, pilot.Firstname, pilot.Lastname, pilot.Callsign, pilot.Colour, pilot.OnlinePilotId)).ConfigureAwait(false);
        }
    }
}
