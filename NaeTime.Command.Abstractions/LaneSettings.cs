namespace NaeTime.Command.Abstractions;

/// <summary>The frequency a timer lane listens on, and the band it's from if it's one of a band's channels.</summary>
public record LaneFrequency(byte? BandId, int FrequencyInMHz);

/// <summary>
/// Settings for a node lane. Only the values given are changed (or confirmed); null leaves a setting as it is.
/// </summary>
/// <param name="PassColour">0xRRGGBB colour flashed on a pass, 0 for no flash.</param>
public record NodeLaneSettings(bool? IsEnabled = null, LaneFrequency? Frequency = null, ushort? EntryThreshold = null, ushort? ExitThreshold = null, uint? PassColour = null, NodeDetectionSettings? Detection = null)
{
    /// <returns>Why the settings can't be used, or null if they can.</returns>
    public string? GetValidationError() => Detection?.GetValidationError();
}

/// <summary>
/// Settings for a LapRF lane. Only the values given are changed (or confirmed); null leaves a setting as it is.
/// </summary>
public record LapRFLaneSettings(bool? IsEnabled = null, LaneFrequency? Frequency = null, ushort? Gain = null, float? Threshold = null);

/// <summary>
/// Settings for an FPVGate lane (one of the gate's nodes). Only the values given are changed (or confirmed); null leaves a setting as it is.
/// </summary>
/// <param name="EntryThreshold">The gate's Enter At level (0-255): a pass starts when RSSI rises above it.</param>
/// <param name="ExitThreshold">The gate's Exit At level (0-255): a pass ends once RSSI has stayed below it for a moment.</param>
public record GateLaneSettings(bool? IsEnabled = null, LaneFrequency? Frequency = null, byte? EntryThreshold = null, byte? ExitThreshold = null);
