using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Hardware.Node.Esp32.Abstractions;

public interface INodeConnection
{
    bool IsConnected { get; }

    ValueTask<bool> SetLaneEnabled(byte Lane, bool isEnabled);
    ValueTask<bool> SetLaneEntryThreshold(byte Lane, ushort threshold);
    ValueTask<bool> SetLaneExitThreshold(byte Lane, ushort threshold);
    ValueTask<bool> SetLaneRadioFrequency(byte Lane,byte? bandId, int frequencyInMhz);
    ValueTask<bool> SetLanePassColour(byte Lane, byte red, byte green, byte blue, ushort flashDurationMs);
    ValueTask<bool> SetAdcAttenuation(byte attenuation);
    ValueTask<bool> SetLaneDetection(byte lane, NaeTime.Command.Abstractions.NodeDetectionSettings settings);
    /// <summary>Asks the node to forget what it has learned about the lane (empty channel level, floor, typical pass height).</summary>
    ValueTask<bool> ResetLaneDetection(byte lane);
    /// <returns>Every lane's detection settings, or null if not connected or the firmware predates automatic detection.</returns>
    Task<IReadOnlyList<NaeTimeNodeLaneDetection>?> GetLaneDetections();
    Task Start();
    Task Stop();

    Task<NaeTimeNodeConfiguration?> GetNodeConfiguration();
    /// <returns>How the node's modules are shared between lanes, or null if not connected or the firmware doesn't report it.</returns>
    Task<NaeTimeNodeModuleConfiguration?> GetModuleConfiguration();
    Task<IEnumerable<NaeTimeNodeLaneConfiguration>> GetAllLaneConfigurations();
    Task<IEnumerable<NaeTimeNodeLaneConfiguration>> GetLaneConfigurations(IEnumerable<byte> lanes);
    Task<IEnumerable<NaeTimeNodeLaneConfiguration>> GetLaneConfigurations(params byte[] lanes);
}