namespace NaeTime.Query.Abstractions.Models;

/// <summary>
/// The time taken between two consecutive detectors on a track.
/// <para>
/// Split <c>n</c> runs from the detector at ordinal <c>n - 1</c> to the detector at ordinal <c>n</c>; the final split
/// runs from the last detector back to the lap gate (ordinal 0). Detectors on different timers don't share a hardware
/// clock, so split durations are timed on the reference clock the timers' clocks are synchronised to.
/// </para>
/// </summary>
/// <param name="IsEstimate">One end wasn't synchronised with its timer's clock, so the split is timed from when the pass reached the server.</param>
public record OpenPracticeSplit(byte SplitNumber, Guid EndDetectionId, TimeSpan Duration, bool IsEstimate = false);
