namespace NaeTime.Hardware.Abstractions;

/// <summary>
/// Connects to a NaeTime node that hasn't been added yet, to check it can be reached and read how many lanes it has.
/// </summary>
public interface INaeTimeNodeProbe
{
    /// <param name="host">IP address or domain name of the node.</param>
    Task<NaeTimeNodeProbeResult> ProbeNetworkNode(string host, ushort port, CancellationToken token = default);
}

/// <param name="Connected">The node accepted a connection.</param>
/// <param name="LaneCount">Lanes configured on the node, or null if it didn't report them (firmware that predates shared modules).</param>
/// <param name="LanesPerModule">Lanes served by each RX5808 module socket (0 = not fitted), or null if not reported.</param>
/// <param name="Error">Why the node couldn't be reached, when <paramref name="Connected"/> is false.</param>
public record NaeTimeNodeProbeResult(bool Connected, byte? LaneCount, byte[]? LanesPerModule, string? Error);
