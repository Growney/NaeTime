namespace NaeTime.Hardware;

/// <summary>What a timer thinks is on a lane (see NaeTime.Query.Abstractions.Models.LaneActivity).</summary>
public enum LaneActivity
{
    Empty,
    Powered,
    Flying,
    Passing,
}

/// <summary>What a timer's pass detection sees on a lane right now (see NaeTime.Query.Abstractions.Models.LaneDetectionStatus).</summary>
/// <param name="HardwareTime">The timer's clock (microseconds) when it sent the status, if it sends one.</param>
/// <param name="ClockEpoch">The run of the timer's clock <paramref name="HardwareTime"/> is from, if known.</param>
/// <param name="UtcTime">When the status was sent on the reference clock; when it was received if the timer's clock isn't synchronised.</param>
public readonly record struct LaneDetectionState(Guid TimerId, byte Lane, LaneActivity Activity, bool IsLearning, bool IsManual, bool IsTesting, ushort Empty, ushort Floor, ushort Noise, ushort Movement, ushort Typical, ushort Entry, ushort Exit, ushort Peak, ulong? HardwareTime, uint? ClockEpoch, DateTime UtcTime);

public enum LanePeakVerdict
{
    Accepted,
    TooSmall,
    BelowTypical,
    TooLong,
}

/// <summary>A peak a timer found on a lane, counted as a pass or not (see NaeTime.Query.Abstractions.Models.LanePeakDetected).</summary>
/// <param name="HardwareTime">The timer's clock (microseconds) at the pass time, if it sends one.</param>
/// <param name="ClockEpoch">The run of the timer's clock <paramref name="HardwareTime"/> is from, if known.</param>
public readonly record struct LanePeak(Guid TimerId, byte Lane, LanePeakVerdict Verdict, DateTime PassUtcTime, TimeSpan Duration, ushort Peak, ushort Floor, ushort Typical, ulong? HardwareTime, uint? ClockEpoch);
