using EventDbLite.Abstractions;
using NaeTime.Events.Domain;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Query.Abstractions.Projections;

namespace NaeTime.Reactions;

/// <summary>Tells the hardware how to reach a gate when it's added or changed.</summary>
public class FPVGateConnectorReactions
{
    private readonly IEventChannel _eventChannel;
    private readonly IProjectionProvider _projectionProvider;

    private PulledAllStreamProjection<IFPVGateProjection>? _gateProjection;

    public FPVGateConnectorReactions(IEventChannel eventChannel, IProjectionProvider projectionProvider)
    {
        _eventChannel = eventChannel ?? throw new ArgumentNullException(nameof(eventChannel));
        _projectionProvider = projectionProvider ?? throw new ArgumentNullException(nameof(projectionProvider));
    }

    private async Task When(FPVGateNetworkDeviceRegistered registered)
    {
        await _eventChannel.PublishAsync(new FPVGateInterfaceConfigured(registered.TimerId, registered.Name, registered.Host, registered.Port));
    }

    private async Task When(FPVGateNetworkConfigurationChanged reconfigured)
    {
        _gateProjection = await _projectionProvider.CloneOrPull(_gateProjection);

        var gate = _gateProjection.Object.GetNetworkFPVGate(reconfigured.TimerId);

        await _eventChannel.PublishAsync(new FPVGateInterfaceConfigured(reconfigured.TimerId, gate?.Name ?? "Unknown", reconfigured.Host, reconfigured.Port));
    }
}
