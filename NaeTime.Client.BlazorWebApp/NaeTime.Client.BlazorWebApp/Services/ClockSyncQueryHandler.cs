using NaeTime.Hardware;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Services;

internal sealed class ClockSyncQueryHandler(ClockSyncMonitor monitor) : IClockSyncQueryHandler
{
    public Task<IReadOnlyList<TimerClockSync>> GetTimerClockSync()
    {
        IReadOnlyList<TimerClockSync> statuses = monitor.GetStatuses()
            .Select(x => new TimerClockSync(
                x.TimerId,
                x.Status.IsSynchronised,
                x.Status.IsRoundTrip,
                x.Status.ClockEpoch,
                x.Status.HardwareTimeNow / 1000.0,
                x.Status.DriftPpm,
                x.Status.Uncertainty?.TotalMilliseconds,
                x.Status.BestRoundTrip?.TotalMilliseconds,
                x.Status.BucketCount,
                x.Status.LastSampleUtcTime,
                x.Status.EpochChanges,
                x.Status.RejectedRoundTrips))
            .ToList();
        return Task.FromResult(statuses);
    }

    public Task<IReadOnlyList<ClockSyncPass>> GetRecentPasses()
    {
        IReadOnlyList<ClockSyncPass> passes = monitor.GetRecentPasses()
            .Select(x => new ClockSyncPass(x.TimerId, x.Lane, x.UtcTime, x.Uncertainty?.TotalMilliseconds, x.ReceivedUtcTime))
            .ToList();
        return Task.FromResult(passes);
    }
}
