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
    /// <returns>The node-wide configuration, or null if the node did not respond.</returns>
    ValueTask<NaeTimeNodeConfiguration?> GetNodeConfiguration(CancellationToken token = default);
}
