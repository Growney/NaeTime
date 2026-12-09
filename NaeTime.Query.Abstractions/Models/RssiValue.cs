namespace NaeTime.Query.Abstractions.Models;

/// <param name="HardwareTime">The timer's clock (microseconds) when the reading was taken, if it sends one.</param>
/// <param name="ClockEpoch">The run of the timer's clock <paramref name="HardwareTime"/> is from, if known.</param>
/// <param name="UtcTime">When the reading was taken on the reference clock; when it was received if the timer's clock wasn't synchronised.</param>
public record RssiValue(Guid TimerId, byte Lane, float Rssi, ulong? HardwareTime, uint? ClockEpoch, DateTime UtcTime);
