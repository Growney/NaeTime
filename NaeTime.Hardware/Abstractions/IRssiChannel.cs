namespace NaeTime.Hardware.Abstractions;

public interface IRssiChannel
{
    /// <param name="hardwareTime">The timer's clock (microseconds) when the reading was taken, if it sends one.</param>
    /// <param name="clockEpoch">The run of the timer's clock <paramref name="hardwareTime"/> is from, if known.</param>
    /// <param name="utcTime">When the reading was taken on the reference clock (see <see cref="NaeTime.Hardware.ClockSynchroniser"/>).</param>
    public void AppendRssi(Guid timerId, byte lane, float rssi, ulong? hardwareTime, uint? clockEpoch, DateTime utcTime);

    /// <summary>What a timer's pass detection sees on a lane, for timers that report it.</summary>
    public void AppendLaneDetection(LaneDetectionState state);

    /// <summary>A peak a timer found on a lane, counted as a pass or not, for timers that report it.</summary>
    public void AppendLanePeak(LanePeak peak);
}
