using NaeTime.Client.BlazorWebApp.Client.Services;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Components.Hardware;

/// <summary>
/// Collects the live RSSI readings, pass detection levels and peaks for one lane of the given timers as they arrive, and hands them
/// over in batches every <see cref="Interval"/>, so a review page adds them a few times a second rather than for every reading.
/// </summary>
public sealed class RssiLiveFeed : IAsyncDisposable
{
    // Well inside the chart's live delay, so batches arrive before they scroll into view
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    /// <summary>What arrived since the last batch, each in the order it arrived.</summary>
    public sealed record Batch(IReadOnlyList<RssiValue> Readings, IReadOnlyList<LaneDetectionStatus> Levels, IReadOnlyList<LanePeakDetected> Peaks)
    {
        public bool IsEmpty => Readings.Count == 0 && Levels.Count == 0 && Peaks.Count == 0;

        /// <summary>The latest time of anything in the batch, on the reference clock.</summary>
        public DateTime? LatestUtcTime
            => Readings.Select(x => x.UtcTime)
                .Concat(Levels.Select(x => x.UtcTime))
                .Concat(Peaks.Select(x => x.PassUtcTime))
                .Select(x => (DateTime?)x)
                .Max();
    }

    private readonly RssiService _service;
    private readonly byte _lane;
    private readonly Func<Batch, Task> _onBatch;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly object _lock = new();
    private IReadOnlySet<Guid> _timerIds;
    private List<RssiValue> _readings = new();
    private List<LaneDetectionStatus> _levels = new();
    private List<LanePeakDetected> _peaks = new();
    private Task? _running;

    /// <param name="onBatch">Called with each batch that has anything in it; not called again until it has finished.</param>
    public RssiLiveFeed(RssiService service, IEnumerable<Guid> timerIds, byte lane, Func<Batch, Task> onBatch)
    {
        _service = service;
        _timerIds = timerIds.ToHashSet();
        _lane = lane;
        _onBatch = onBatch;
    }

    /// <summary>The timers to collect from, such as when the track's timers change.</summary>
    public void SetTimers(IEnumerable<Guid> timerIds)
    {
        lock (_lock)
        {
            _timerIds = timerIds.ToHashSet();
        }
    }

    public async Task StartAsync()
    {
        if (_running != null)
        {
            return;
        }
        _service.OnRssiReceived += OnRssi;
        _service.OnLaneDetectionReceived += OnLevels;
        _service.OnLanePeakReceived += OnPeak;
        _running = RunAsync(_cancellation.Token);
        try
        {
            await _service.StartAsync();
        }
        catch
        {
            // The connection retries by itself
        }
    }

    private bool Includes(Guid timerId, byte lane) => lane == _lane && _timerIds.Contains(timerId);

    private void OnRssi(RssiValue value)
    {
        lock (_lock)
        {
            if (Includes(value.TimerId, value.Lane))
            {
                _readings.Add(value);
            }
        }
    }

    private void OnLevels(LaneDetectionStatus status)
    {
        lock (_lock)
        {
            if (Includes(status.TimerId, status.Lane))
            {
                _levels.Add(status);
            }
        }
    }

    private void OnPeak(LanePeakDetected peak)
    {
        lock (_lock)
        {
            if (Includes(peak.TimerId, peak.Lane))
            {
                _peaks.Add(peak);
            }
        }
    }

    private async Task RunAsync(CancellationToken token)
    {
        using PeriodicTimer timer = new(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                Batch batch;
                lock (_lock)
                {
                    batch = new Batch(_readings, _levels, _peaks);
                    _readings = new();
                    _levels = new();
                    _peaks = new();
                }
                if (batch.IsEmpty)
                {
                    continue;
                }
                try
                {
                    await _onBatch(batch);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // A page that couldn't add one batch still takes the next
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        _service.OnRssiReceived -= OnRssi;
        _service.OnLaneDetectionReceived -= OnLevels;
        _service.OnLanePeakReceived -= OnPeak;
        _cancellation.Cancel();
        if (_running != null)
        {
            await _running;
        }
        _cancellation.Dispose();
    }
}
