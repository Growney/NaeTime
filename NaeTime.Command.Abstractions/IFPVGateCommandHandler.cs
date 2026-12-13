namespace NaeTime.Command.Abstractions;

/// <summary>
/// An FPVGate, timed through the RotorHazard interface in its firmware. Each of the gate's receiver nodes is a lane.
/// </summary>
public interface IFPVGateCommandHandler
{
    /// <param name="host">IP address or domain name of the gate, see <see cref="NetworkHost"/>.</param>
    /// <param name="lanes">How many nodes the gate has: 1 for the RX5808 gate, 8 for the multi-pilot gate.</param>
    public Task RegisterNetworkGate(Guid id, string name, string host, ushort port, byte lanes);
    /// <param name="host">IP address or domain name of the gate, see <see cref="NetworkHost"/>.</param>
    public Task ReconfigureNetworkDevice(Guid id, string host, ushort port);
    public Task RenameDevice(Guid id, string name);

    /// <summary>Asks for the settings given on a lane. Settings that aren't given stay as they were asked for before.</summary>
    public Task RequestLaneSettings(Guid id, byte lane, GateLaneSettings settings);
    /// <summary>The gate has the settings given on a lane. Settings that aren't given stay as they were confirmed before.</summary>
    public Task ConfirmLaneSettings(Guid id, byte lane, GateLaneSettings settings);
    /// <summary>The settings given couldn't be set on a lane.</summary>
    public Task FailLaneSettings(Guid id, byte lane, GateLaneSettings settings, string reason);

    public Task SetupLaneForSession(Guid id, byte lane, bool isEnabled, byte? bandId, int frequencyInMHz);
    public Task RequestLaneStatus(Guid id, byte lane, bool isEnabled);
    public Task RequestLaneFrequency(Guid id, byte lane, byte? bandId, int frequencyInMHz);
    public Task RequestLaneEntryThreshold(Guid id, byte lane, byte threshold);
    public Task RequestLaneExitThreshold(Guid id, byte lane, byte threshold);

    /// <summary>
    /// Updates the gate's lane count to the number of nodes it reported, adding any lanes that are new.
    /// </summary>
    public Task ConfirmLaneCount(Guid id, byte lanes);

    /// <summary>
    /// The gate's nodes may have changed while it stayed connected (such as its receiver being changed in its web page), so how many
    /// it has and each one's settings are read from it again.
    /// </summary>
    public Task MarkConfigurationUnconfirmed(Guid id);

    public Task MarkAsConnected(Guid id);
    public Task MarkAsDisconnected(Guid id);
}
