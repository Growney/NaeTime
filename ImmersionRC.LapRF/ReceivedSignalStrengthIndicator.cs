namespace ImmersionRC.LapRF;

/// <param name="realTimeClockTime">The LapRF's clock (microseconds) as it sent the status record holding the reading.</param>
/// <param name="receivedUtcTime">When the status record arrived, on the clock given to the protocol.</param>
public struct ReceivedSignalStrengthIndicator(byte laneId, float level, ulong? realTimeClockTime, DateTime receivedUtcTime)
{
    public byte LaneId { get; } = laneId;
    public float Level { get; } = level;
    public ulong? RealTimeClockTime { get; } = realTimeClockTime;
    public DateTime ReceivedUtcTime { get; } = receivedUtcTime;
}
