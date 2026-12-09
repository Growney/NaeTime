namespace NaeTime.Query.Abstractions.Models;

/// <summary>
/// How a NaeTime node finds passes on a lane; see NodeDetectionSettings in NaeTime.Command.Abstractions for what each value means.
/// </summary>
public record NaeTimeNodeDetectionSettings(bool IsAutomatic, byte EntryPercent, byte ExitPercent, byte AcceptPercent, byte TimingPercent, ushort MinimumPeakHeight, ushort PoweredMargin, ushort FlyingMovement, ushort MergeMilliseconds);

/// <summary>What a timer thinks is on a lane, best first guess.</summary>
public enum LaneActivity
{
    /// <summary>Nothing on the frequency: RSSI is at the empty channel level.</summary>
    Empty,
    /// <summary>A drone is powered on (the floor is above the empty channel level) but not moving much.</summary>
    Powered,
    /// <summary>Best guess that a drone is flying: RSSI is moving around a lot, or there was a pass recently.</summary>
    Flying,
    /// <summary>A drone is passing the gate: RSSI is above the entry level.</summary>
    Passing,
}

/// <summary>
/// What a timer's pass detection sees on a lane right now. Levels are in the timer's RSSI scale.
/// </summary>
/// <param name="IsLearning">No passes seen yet (since the lane was tuned or reset), so the minimum peak height stands in for a typical pass.</param>
/// <param name="IsManual">The lane uses its entry and exit thresholds as set, rather than levels that follow the floor.</param>
/// <param name="IsTesting">A test detection is being played into the lane.</param>
/// <param name="Empty">RSSI with nothing on the frequency: the lowest the floor has been.</param>
/// <param name="Floor">The background RSSI, without passes.</param>
/// <param name="Noise">How much RSSI jitters while steady.</param>
/// <param name="Movement">How much RSSI has been moving around over the last second; high while a drone flies.</param>
/// <param name="Typical">Typical pass height above the floor, from recent passes; 0 while learning.</param>
/// <param name="Entry">RSSI level a pass starts at.</param>
/// <param name="Exit">RSSI level a pass ends at; 0 when automatic and no pass is in progress (it is set from each pass's peak).</param>
/// <param name="Peak">Highest RSSI of the pass in progress, 0 outside a pass.</param>
/// <param name="HardwareTime">The timer's clock (microseconds) when it sent the status, if it sends one.</param>
/// <param name="ClockEpoch">The run of the timer's clock <paramref name="HardwareTime"/> is from, if known.</param>
/// <param name="UtcTime">When the status was sent on the reference clock; when it was received if the timer's clock wasn't synchronised.</param>
public record LaneDetectionStatus(Guid TimerId, byte Lane, LaneActivity Activity, bool IsLearning, bool IsManual, bool IsTesting, ushort Empty, ushort Floor, ushort Noise, ushort Movement, ushort Typical, ushort Entry, ushort Exit, ushort Peak, ulong? HardwareTime, uint? ClockEpoch, DateTime UtcTime);

public enum LanePeakVerdict
{
    /// <summary>Counted as a pass.</summary>
    Accepted,
    /// <summary>Lower than the minimum peak height above the floor.</summary>
    TooSmall,
    /// <summary>Much lower than recent passes (below the accept percentage of a typical pass).</summary>
    BelowTypical,
    /// <summary>Stayed above the entry level too long to be a drone flying past: something is sitting by the gate.</summary>
    TooLong,
}

/// <summary>
/// A peak a timer's pass detection found on a lane, counted as a pass or not.
/// </summary>
/// <param name="PassUtcTime">The pass time (or when the peak would have been timed), on the reference clock.</param>
/// <param name="Duration">How long RSSI was above the entry level.</param>
/// <param name="Peak">Highest RSSI of the peak.</param>
/// <param name="Floor">The floor the peak rose from.</param>
/// <param name="Typical">Typical pass height when the peak was judged, 0 if there wasn't one yet.</param>
/// <param name="HardwareTime">The timer's clock (microseconds) at the pass time, if it sends one.</param>
/// <param name="ClockEpoch">The run of the timer's clock <paramref name="HardwareTime"/> is from, if known.</param>
public record LanePeakDetected(Guid TimerId, byte Lane, LanePeakVerdict Verdict, DateTime PassUtcTime, TimeSpan Duration, ushort Peak, ushort Floor, ushort Typical, ulong? HardwareTime, uint? ClockEpoch)
{
    /// <summary>How far the peak rose above the floor.</summary>
    public int Height => Math.Max(0, Peak - Floor);
}

/// <summary>A lane's stored pass detection levels and peaks, from every timer, in time order.</summary>
public record LaneDetectionHistory(IReadOnlyList<LaneDetectionStatus> Levels, IReadOnlyList<LanePeakDetected> Peaks)
{
    public static LaneDetectionHistory Empty { get; } = new([], []);
}
