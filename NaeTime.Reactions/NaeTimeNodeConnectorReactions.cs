using EventDbLite.Abstractions;
using NaeTime.Events.Domain;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Query.Abstractions.Projections;
using System;
using System.Collections.Generic;
using System.Text;

namespace NaeTime.Reactions;

public class NaeTimeNodeConnectorReactions
{
    private readonly IEventChannel _eventChannel;
    private readonly IProjectionProvider _projectionProvider;

    private PulledAllStreamProjection<INaeTimeNodeProjection>? _nodeProjection;

    public NaeTimeNodeConnectorReactions(IEventChannel eventChannel, IProjectionProvider projectionProvider)
    {
        _eventChannel = eventChannel ?? throw new ArgumentNullException(nameof(eventChannel));
        _projectionProvider = projectionProvider ?? throw new ArgumentNullException(nameof(projectionProvider));
    }

    private async Task When(NaeTimeNodeNetworkDeviceRegistered registered)
    {
        await _eventChannel.PublishAsync(new NaeTimeNodeInterfaceConfigured(registered.TimerId, registered.Name, registered.IPAddress, registered.Port));
    }
    private async Task When(NaeTimeNodeNetworkConfigurationChanged reconfigured)
    {
        _nodeProjection = await _projectionProvider.CloneOrPull(_nodeProjection);

        var node = _nodeProjection.Object.GetNetworkNaeTimeNode(reconfigured.TimerId);

        await _eventChannel.PublishAsync(new NaeTimeNodeInterfaceConfigured(reconfigured.TimerId, node?.Name ?? "Unknown", reconfigured.IPAddress, reconfigured.Port));
    }
    private async Task When(NaeTimeNodeRenamed renamed)
    {
        _nodeProjection = await _projectionProvider.CloneOrPull(_nodeProjection);

        var node = _nodeProjection.Object.GetNetworkNaeTimeNode(renamed.TimerId);

        await _eventChannel.PublishAsync(new NaeTimeNodeInterfaceConfigured(renamed.TimerId, renamed.Name, node?.IPAddress ?? string.Empty, node?.Port ?? 0));
    }
}
