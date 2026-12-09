namespace NaeTime.Query.Abstractions.Models;

/// <param name="IsSynchronised">The timer's times are being mapped onto the reference clock.</param>
/// <param name="IsRoundTrip">
/// Synchronised by asking the timer for its time, accurate to about half the round trip. Otherwise from timestamps the timer sent
/// unasked, which can't account for the network delay, so times between it and other timers may be out by a millisecond or two.
/// </param>
/// <param name="ClockEpoch">The run of the timer's clock being synchronised (a new one each time the timer restarts).</param>
/// <param name="HardwareTimeNowMs">What the timer's clock reads now, in milliseconds (usually since it started).</param>
/// <param name="DriftPpm">How fast the timer's clock gains (negative) or loses (positive) on the reference clock, in parts per million.</param>
/// <param name="UncertaintyMs">How far out a time from the timer could be once mapped onto the reference clock.</param>
/// <param name="BestRoundTripMs">The quickest request/response to the timer, less its time to respond.</param>
/// <param name="BucketCount">How many 2 second buckets of samples the mapping is fitted to (up to 5 minutes' worth).</param>
/// <param name="LastSampleUtcTime">When the last sample of the timer's clock arrived.</param>
/// <param name="EpochChanges">How many times the timer's clock has restarted (or jumped) since the server started.</param>
/// <param name="RejectedRoundTrips">
/// Time answers thrown away because they disagreed with the timestamps on the timer's other messages: held up on the network, or
/// from a different clock. A timer whose answers are all thrown away is synchronised one way.
/// </param>
public record TimerClockSync(Guid TimerId, bool IsSynchronised, bool IsRoundTrip, uint? ClockEpoch, double? HardwareTimeNowMs, double DriftPpm, double? UncertaintyMs, double? BestRoundTripMs, int BucketCount, DateTime? LastSampleUtcTime, int EpochChanges, int RejectedRoundTrips);

/// <param name="UtcTime">When the pass happened, on the reference clock.</param>
/// <param name="UncertaintyMs">How far out <paramref name="UtcTime"/> could be; null when the timer's clock wasn't synchronised (it's when the pass arrived).</param>
/// <param name="ReceivedUtcTime">When the server received the pass.</param>
public record ClockSyncPass(Guid TimerId, byte Lane, DateTime UtcTime, double? UncertaintyMs, DateTime ReceivedUtcTime);
