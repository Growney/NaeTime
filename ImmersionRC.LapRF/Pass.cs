namespace ImmersionRC.LapRF;

/// <param name="realTimeClockTime">The LapRF's clock (microseconds) at the pass.</param>
/// <param name="receivedUtcTime">When the passing record arrived, on the clock given to the protocol.</param>
public struct Pass(uint passingNumber, byte pilotId, byte laneId, uint timestamp, ulong realTimeClockTime, DateTime receivedUtcTime)
{
    public uint PassingNumber { get; } = passingNumber;
    public byte PilotId { get; } = pilotId;
    public byte LaneId { get; } = laneId;
    public uint Timestamp { get; } = timestamp;
    public ulong RealTimeClockTime { get; } = realTimeClockTime;
    public DateTime ReceivedUtcTime { get; } = receivedUtcTime;
}
