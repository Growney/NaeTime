namespace NaeTime.Hardware.Node.Esp32;

/// <param name="RealTimeClockTime">The node's clock (microseconds since it booted) when the reading was taken.</param>
/// <param name="BootId">Identifies the run of the node's clock: a new one every time it boots.</param>
/// <param name="ReceivedUtcTime">When the reading reached the server, on the reference clock.</param>
public readonly record struct ReceivedSignalStrengthIndicator(byte Lane, ushort Level, ulong RealTimeClockTime, uint BootId, DateTime ReceivedUtcTime);
