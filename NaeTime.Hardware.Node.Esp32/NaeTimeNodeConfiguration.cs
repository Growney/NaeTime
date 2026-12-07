namespace NaeTime.Hardware.Node.Esp32;

/// <summary>
/// Node-wide (not per-lane) configuration reported by the node.
/// </summary>
/// <param name="AdcAttenuation">Attenuation of the RSSI ADCs: 0 = 0dB, 1 = 2.5dB, 2 = 6dB, 3 = 11dB.</param>
public record NaeTimeNodeConfiguration(byte AdcAttenuation);
