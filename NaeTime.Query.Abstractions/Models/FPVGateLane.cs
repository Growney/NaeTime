namespace NaeTime.Query.Abstractions.Models;

/// <param name="EntryThreshold">The gate's Enter At level (0-255).</param>
/// <param name="ExitThreshold">The gate's Exit At level (0-255).</param>
public record FPVGateLane(byte LaneId, RequestableValue<bool?> IsEnabled, RequestableValue<byte?> EntryThreshold, RequestableValue<byte?> ExitThreshold, RequestableValue<byte?> BandId, RequestableValue<int?> FrequencyInMHz) : TuneableLane(BandId, FrequencyInMHz);
