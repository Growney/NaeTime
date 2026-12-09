namespace NaeTime.Hardware.Node.Esp32;

/// <param name="Time">The node's clock (microseconds since it booted) at the middle of the pass.</param>
/// <param name="BootId">Identifies the run of the node's clock <paramref name="Time"/> is from: a new one every time it boots.</param>
/// <param name="ReceivedUtcTime">When the pass reached the server, on the reference clock.</param>
public record Pass(byte Lane, ulong Time, uint BootId, DateTime ReceivedUtcTime);
