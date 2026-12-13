namespace NaeTime.Hardware.Abstractions;

/// <summary>
/// Asks an FPVGate that hasn't been added yet for its RotorHazard interface's info, to check it can be reached and read how many
/// nodes (lanes) it has.
/// </summary>
public interface IFPVGateProbe
{
    /// <param name="host">IP address or domain name of the gate.</param>
    Task<FPVGateProbeResult> ProbeNetworkGate(string host, ushort port, CancellationToken token = default);
}

/// <param name="Connected">The gate answered with its RotorHazard interface's info.</param>
/// <param name="LaneCount">How many nodes the gate has: 1 for the RX5808 gate, 8 for the multi-pilot gate.</param>
/// <param name="FirmwareVersion">The firmware version the gate reported, if it did.</param>
/// <param name="Error">Why the gate couldn't be used, when <paramref name="Connected"/> is false.</param>
public record FPVGateProbeResult(bool Connected, byte? LaneCount, string? FirmwareVersion, string? Error);
