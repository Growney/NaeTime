using NaeTime.Collections;
using NaeTime.Hardware.Abstractions;

namespace NaeTime.Hardware;

internal class RssiChannel : IRssiChannel
{
    public AwaitableQueue<RssiValue> ChannelQueue { get; } = new(0);
    // LaneDetectionState and LanePeak, in the order they arrived
    public AwaitableQueue<object> DetectionQueue { get; } = new(5000);

    public void AppendRssi(Guid timerId, byte lane, float rssi, ulong? hardwareTime, uint? clockEpoch, DateTime utcTime)
    {
        ChannelQueue.Enqueue(new RssiValue(timerId, lane, rssi, hardwareTime, clockEpoch, utcTime));
    }

    public void AppendLaneDetection(LaneDetectionState state) => DetectionQueue.Enqueue(state);

    public void AppendLanePeak(LanePeak peak) => DetectionQueue.Enqueue(peak);
}
