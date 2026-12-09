using NaeTime.Collections;
using NaeTime.Hardware.Abstractions;

namespace NaeTime.Hardware;

internal class RssiChannel : IRssiChannel
{
    public AwaitableQueue<RssiValue> ChannelQueue { get; } = new(0);

    public void AppendRssi(Guid timerId, byte lane, float rssi, ulong? hardwareTime, uint? clockEpoch, DateTime utcTime)
    {
        ChannelQueue.Enqueue(new RssiValue(timerId, lane, rssi, hardwareTime, clockEpoch, utcTime));
    }
}
