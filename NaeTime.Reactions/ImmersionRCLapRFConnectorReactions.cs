using EventDbLite.Abstractions;
using NaeTime.Events.Domain;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Query.Abstractions.Projections;
using System;
using System.Collections.Generic;
using System.Text;

namespace NaeTime.Reactions;

public class ImmersionRCLapRFConnectorReactions
{
    private readonly IEventChannel _eventChannel;
    private readonly IProjectionProvider _projectionProvider;

    private PulledAllStreamProjection<IImmersionRCProjection>? _lapRFProjection;

    public ImmersionRCLapRFConnectorReactions(IEventChannel eventChannel, IProjectionProvider projectionProvider)
    {
        _eventChannel = eventChannel ?? throw new ArgumentNullException(nameof(eventChannel));
        _projectionProvider = projectionProvider ?? throw new ArgumentNullException(nameof(projectionProvider));
    }

    private async Task When(ImmersionRCLapRFNetworkDeviceRegistered registered)
    {
        await _eventChannel.PublishAsync(new ImmersionRCLapRFInterfaceConfigured(registered.TimerId, registered.Name, registered.IPAddress, registered.Port));
    }
    private async Task When(ImmersionRCLapRFNetworkConfigurationChanged reconfigured)
    {
        _lapRFProjection = await _projectionProvider.CloneOrPull(_lapRFProjection);

        var lapRF = _lapRFProjection.Object.GetImmersionRCLapRF(reconfigured.TimerId);

        await _eventChannel.PublishAsync(new ImmersionRCLapRFInterfaceConfigured(reconfigured.TimerId, lapRF?.Name ?? "Unknown", reconfigured.IPAddress, reconfigured.Port));
    }
    private async Task When(ImmersionRCLapRFRenamed renamed)
    {
        _lapRFProjection = await _projectionProvider.CloneOrPull(_lapRFProjection);

        var lapRF = _lapRFProjection.Object.GetImmersionRCLapRF(renamed.TimerId);

        await _eventChannel.PublishAsync(new ImmersionRCLapRFInterfaceConfigured(renamed.TimerId, renamed.Name, lapRF?.IPAddress ?? string.Empty, lapRF?.Port ?? 0));
    }
}
