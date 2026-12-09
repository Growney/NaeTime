namespace NaeTime.Query.Abstractions.Models;

/// <param name="HardwareTime">The timer's own clock (microseconds) at the detection; null for most manual detections.</param>
/// <param name="ClockEpoch">
/// The run of the timer's clock <paramref name="HardwareTime"/> is from. Two of a timer's detections are timed by their hardware
/// times only when they're from the same run.
/// </param>
/// <param name="UtcTime">When the detection happened, on the server's reference clock.</param>
/// <param name="TimeUncertainty">
/// How far out <paramref name="UtcTime"/> could be. Null when it couldn't be synchronised with the timer's clock (it's when the pass
/// reached the server) or it was added by hand.
/// </param>
/// <param name="IsStatusSet">
/// The detection's validity was set (by a marshal, or when a missed pass was added) rather than decided automatically when it was
/// recorded. Race passes held after the race was done count once their validity has been set.
/// </param>
public record Detection(Guid Id, Guid? SessionId, Guid? TrackId, Guid? PilotId, Guid? TimerId, bool IsValid, byte Lane, ulong? HardwareTime, uint? ClockEpoch, DateTime UtcTime, TimeSpan? TimeUncertainty, bool IsStatusSet = false) : ITimingOccasion
{
    /// <summary>Whether the time between this detection and <paramref name="other"/> can be measured on the timer's own clock.</summary>
    public bool SharesHardwareClockWith(Detection other)
        => TimerId.HasValue && TimerId == other.TimerId
        && HardwareTime.HasValue && other.HardwareTime.HasValue
        && ClockEpoch.HasValue && ClockEpoch == other.ClockEpoch;

    /// <summary>
    /// The time from <paramref name="start"/> to <paramref name="end"/> (never negative). On the timer's own clock when both are from
    /// the same run of it, as that's exact; otherwise on the reference clock, where the timers' clocks are synchronised.
    /// </summary>
    public static TimeSpan Between(Detection start, Detection end)
    {
        if (start.SharesHardwareClockWith(end))
        {
            ulong startTime = start.HardwareTime!.Value;
            ulong endTime = end.HardwareTime!.Value;
            return TimeSpan.FromMicroseconds(endTime >= startTime ? endTime - startTime : startTime - endTime);
        }
        return (end.UtcTime - start.UtcTime).Duration();
    }

    /// <summary>
    /// The time between the two isn't exact: one of them wasn't synchronised with its timer's clock, so its time is when it reached
    /// the server. Timed on one timer's clock it's always exact.
    /// </summary>
    public static bool IsEstimate(Detection start, Detection end)
        => !start.SharesHardwareClockWith(end) && (IsUnsynchronisedHardware(start) || IsUnsynchronisedHardware(end));

    private static bool IsUnsynchronisedHardware(Detection detection) => detection.HardwareTime.HasValue && !detection.TimeUncertainty.HasValue;
}
