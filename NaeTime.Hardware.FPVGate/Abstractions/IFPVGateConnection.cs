using NaeTime.Hardware.FPVGate.Models;

namespace NaeTime.Hardware.FPVGate.Abstractions;

public interface IFPVGateConnection
{
    /// <summary>The gate is linked and its passes and RSSI are being received.</summary>
    bool IsConnected { get; }

    /// <summary>What the gate said about itself when it was last asked, or null if it hasn't been reached.</summary>
    FPVGateInfo? Info { get; }

    /// <summary>Asks the gate about itself again.</summary>
    /// <returns>Its info, or null if it couldn't be reached.</returns>
    Task<FPVGateInfo?> ReadInfoAsync(CancellationToken token = default);

    /// <summary>Sets a node's settings; those that are null are left as they are.</summary>
    /// <param name="frequencyInMHz">0 turns the node off on a multi-pilot gate (see <see cref="FPVGateInfo.CanTurnNodesOff"/>).</param>
    /// <returns>The node as the gate stored it, or null if the gate couldn't be reached.</returns>
    Task<FPVGateNode?> SetNodeAsync(byte lane, int? frequencyInMHz, byte? entryThreshold, byte? exitThreshold, CancellationToken token = default);

    /// <summary>
    /// The gate has nothing to disable a node with (other than turning a multi-pilot gate's off), so the passes and RSSI of a lane that
    /// isn't enabled are dropped as they arrive. Every lane starts enabled.
    /// </summary>
    void SetLaneEnabled(byte lane, bool isEnabled);
    bool IsLaneEnabled(byte lane);

    Task Start();
    Task Stop();
}
