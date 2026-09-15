using EventDbLite.Abstractions;
using NaeTime.Events.Domain;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Query.Abstractions.Projections;
using System;
using System.Collections.Generic;
using System.Text;

namespace NaeTime.Reactions;

public class ElrsBackpackConnectorReactions
{
    private readonly IEventChannel _eventChannel;
    private readonly IProjectionProvider _projectionProvider;

    private PulledAllStreamProjection<IELRSBackpackProjection>? _backpackProjection;

    public ElrsBackpackConnectorReactions(IEventChannel eventChannel, IProjectionProvider projectionProvider)
    {
        _eventChannel = eventChannel ?? throw new ArgumentNullException(nameof(eventChannel));
        _projectionProvider = projectionProvider ?? throw new ArgumentNullException(nameof(projectionProvider));
    }

    private async Task When(ELRSBackpackInterfaceAdded added)
    {
        await _eventChannel.PublishAsync(new ELRSBackpackInterfaceConfigured(added.Id, added.Name, added.ComPort));
    }
    private async Task When(ELRSBackpackInterfaceComPortReconfigured reconfigured)
    {
        _backpackProjection = await _projectionProvider.CloneOrPull(_backpackProjection);

        var backpack = _backpackProjection.Object.GetSerialELRSBackpackInterface(reconfigured.Id);

        await _eventChannel.PublishAsync(new ELRSBackpackInterfaceConfigured(reconfigured.Id, backpack?.Name ?? "Unknown", reconfigured.ComPort));
    }
    private async Task When(ELRSBackpackInterfaceRenamed renamed)
    {
        _backpackProjection = await _projectionProvider.CloneOrPull(_backpackProjection);

        var backpack = _backpackProjection.Object.GetSerialELRSBackpackInterface(renamed.Id);

        await _eventChannel.PublishAsync(new ELRSBackpackInterfaceConfigured(renamed.Id, renamed.Name, backpack?.ComPort ?? string.Empty));
    }
}
