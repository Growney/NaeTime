namespace NaeTime.Hardware.Node.Esp32.Abstractions;
public interface INodeConfigurationProtocol : INodeSubProtocol
{
    ValueTask<bool> SetLaneFrequency(byte lane,byte? bandId, ushort frequencyInMHz, CancellationToken token = default);
    ValueTask<bool> SetEntryThreshold(byte lane, ushort threshold, CancellationToken token = default);
    ValueTask<bool> SetExitThreshold(byte lane, ushort threshold, CancellationToken token = default);
    ValueTask<bool> SetLaneEnabled(byte lane, bool isEnabled, CancellationToken token = default);
    /// <summary>
    /// Sets the colour the node's LEDs flash for <paramref name="flashDurationMs"/> when a pass is detected on the lane.
    /// A duration of 0 or a colour of 0,0,0 disables the flash.
    /// </summary>
    ValueTask<bool> SetLanePassColour(byte lane, byte red, byte green, byte blue, ushort flashDurationMs, CancellationToken token = default);

    /// <summary>
    /// Sets the attenuation of every lane's RSSI ADC: 0 = 0dB, 1 = 2.5dB, 2 = 6dB, 3 = 11dB.
    /// Higher attenuation widens the ADC input range so a strong RSSI signal doesn't saturate.
    /// </summary>
    ValueTask<bool> SetAdcAttenuation(byte attenuation, CancellationToken token = default);

    ValueTask<IEnumerable<NaeTimeNodeLaneConfiguration>> GetLaneConfiguration(IEnumerable<byte> laneIds);

    ValueTask<bool> SetLaneDetection(byte lane, NaeTime.Command.Abstractions.NodeDetectionSettings settings, CancellationToken token = default);
    /// <summary>Asks the node to forget what it has learned about the lane (empty channel level, floor, typical pass height).</summary>
    ValueTask<bool> ResetLaneDetection(byte lane, CancellationToken token = default);
    /// <returns>The lanes' detection settings, or null if the node didn't reply within <paramref name="timeout"/> (firmware that predates automatic detection).</returns>
    ValueTask<IReadOnlyList<NaeTimeNodeLaneDetection>?> GetLaneDetection(IEnumerable<byte> laneIds, TimeSpan timeout, CancellationToken token = default);
    /// <returns>The node-wide configuration, or null if the node did not respond.</returns>
    ValueTask<NaeTimeNodeConfiguration?> GetNodeConfiguration(CancellationToken token = default);

    /// <summary>
    /// Reads how the node's RX5808 modules are shared between lanes, which gives the number of lanes the node has.
    /// </summary>
    /// <returns>The module configuration, or null if the node did not respond within <paramref name="timeout"/> (including firmware that predates shared modules).</returns>
    ValueTask<NaeTimeNodeModuleConfiguration?> GetModuleConfiguration(TimeSpan timeout, CancellationToken token = default);
}
