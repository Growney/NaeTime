namespace NaeTime.Hardware.Node.Esp32;

/// <param name="PassColour">0xRRGGBB colour the node flashes on a pass on this lane, 0 when the lane has no pass flash.</param>
public record NaeTimeNodeLaneConfiguration(byte Lane, byte? BandId, int FrequencyInMhz, bool IsEnabled, ushort EntryThreshold, ushort ExitThreshold, uint PassColour);
