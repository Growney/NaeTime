using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Query.Abstractions;

/// <summary>
/// How well each connected timer's clock is synchronised with the server's reference clock, and the timers' recent passes so
/// passes seen by several timers at once (such as two timers on the same gate) can be compared to check it.
/// </summary>
public interface IClockSyncQueryHandler
{
    Task<IReadOnlyList<TimerClockSync>> GetTimerClockSync();

    /// <summary>The most recent passes from every timer, newest first.</summary>
    Task<IReadOnlyList<ClockSyncPass>> GetRecentPasses();
}
