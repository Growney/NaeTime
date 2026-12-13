namespace NaeTime.Hardware.FPVGate.Models;

/// <summary>What a gate's /api/rh/info says about it.</summary>
/// <param name="ApiVersion">1 sends passes and RSSI on /events among the web page's own events, 2 (firmware 1.9.0 on) on /api/rh/events.</param>
/// <param name="Nodes">Each receiver node, which is a lane: one on the RX5808 gate, eight on the multi-pilot gate.</param>
public sealed record FPVGateInfo(int ApiVersion, string? FirmwareVersion, int MinimumFrequencyInMHz, int MaximumFrequencyInMHz, IReadOnlyList<FPVGateNode> Nodes)
{
    /// <summary>
    /// A multi-pilot gate turns a node off when it's set to 0 MHz, which leaves its receiver more time for the other nodes. The single
    /// receiver gate ignores 0 and stays on the frequency it had.
    /// </summary>
    public bool CanTurnNodesOff => Nodes.Count > 1;

    public bool IsInRange(int frequencyInMHz) => frequencyInMHz >= MinimumFrequencyInMHz && frequencyInMHz <= MaximumFrequencyInMHz;

    public FPVGateInfo WithNode(int index, FPVGateNode node)
    {
        if (index < 0 || index >= Nodes.Count)
        {
            return this;
        }
        FPVGateNode[] nodes = [.. Nodes];
        nodes[index] = node;
        return this with { Nodes = nodes };
    }
}

/// <summary>A node's settings on the gate.</summary>
/// <param name="FrequencyInMHz">0 when the node is off (multi-pilot gate only).</param>
/// <param name="EntryThreshold">Enter At: a pass starts when RSSI (0-255) rises above it.</param>
/// <param name="ExitThreshold">Exit At: a pass ends once RSSI has stayed below it for 300 ms.</param>
public sealed record FPVGateNode(int FrequencyInMHz, byte EntryThreshold, byte ExitThreshold);
