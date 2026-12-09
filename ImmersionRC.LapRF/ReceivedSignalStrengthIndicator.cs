namespace ImmersionRC.LapRF;
public struct ReceivedSignalStrengthIndicator(byte laneId, float level, ulong? realTimeClockTime, DateTime utcNode)
{
    public byte LaneId { get; } = laneId;
    public float Level { get; } = level;
    public ulong? RealTimeClockTime { get; } = realTimeClockTime;
    public DateTime UtcNow { get; }
}
