namespace NaeTime.Query.Abstractions.Models;
/// <param name="PassColour">0xRRGGBB colour flashed on a pass, 0 for no flash.</param>
public record NaeTimeNodeLane(byte LaneId, RequestableValue<bool?> IsEnabled, RequestableValue<ushort?> EntryThreshold, RequestableValue<ushort?> ExitThreshold, RequestableValue<byte?> BandId, RequestableValue<int?> FrequencyInMHz, RequestableValue<NaeTimeNodeDetectionSettings?> Detection, RequestableValue<uint?> PassColour) : TuneableLane(BandId, FrequencyInMHz);
