using NaeTime.Hardware.Abstractions;
using System.Collections.Concurrent;

namespace NaeTime.Hardware;

/// <summary>A pass a timer reported, kept so passes on different timers can be compared to check their clocks agree.</summary>
/// <param name="UtcTime">When the pass happened, on the reference clock.</param>
/// <param name="Uncertainty">How far out <paramref name="UtcTime"/> could be; null when the timer's clock wasn't synchronised.</param>
/// <param name="ReceivedUtcTime">When the server received it.</param>
public sealed record MonitoredPass(Guid TimerId, byte Lane, DateTime UtcTime, TimeSpan? Uncertainty, DateTime ReceivedUtcTime);

/// <summary>
/// Keeps each connected timer's <see cref="ClockSynchroniser"/> and its recent passes, so how well the clocks are synchronised can be
/// shown and checked.
/// </summary>
public sealed class ClockSyncMonitor(IReferenceClock clock)
{
    private const int MaximumPasses = 200;

    private readonly ConcurrentDictionary<Guid, ClockSynchroniser> _synchronisers = new();
    private readonly ConcurrentQueue<MonitoredPass> _passes = new();

    public void Register(Guid timerId, ClockSynchroniser synchroniser) => _synchronisers[timerId] = synchroniser;

    public void Unregister(Guid timerId, ClockSynchroniser synchroniser) => _synchronisers.TryRemove(new KeyValuePair<Guid, ClockSynchroniser>(timerId, synchroniser));

    public void RecordPass(Guid timerId, byte lane, ResolvedTime time, DateTime receivedUtcTime)
    {
        _passes.Enqueue(new MonitoredPass(timerId, lane, time.UtcTime, time.Uncertainty, receivedUtcTime));
        while (_passes.Count > MaximumPasses && _passes.TryDequeue(out _))
        {
        }
    }

    public IReadOnlyList<(Guid TimerId, ClockSyncStatus Status)> GetStatuses()
    {
        DateTime utcNow = clock.UtcNow;
        return _synchronisers.Select(x => (x.Key, x.Value.GetStatus(utcNow))).ToList();
    }

    /// <summary>The most recent passes, newest first.</summary>
    public IReadOnlyList<MonitoredPass> GetRecentPasses() => _passes.Reverse().ToList();
}
