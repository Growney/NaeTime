using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using NaeTime.Client.BlazorWebApp.Hubs;
using NaeTime.Hardware;
using NaeTime.Hardware.Abstractions;
using QueryModels = NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Services;

/// <summary>
/// Sends the live RSSI readings, pass detection levels and peaks to the browsers that ask for them (see <see cref="RssiHub"/>).
/// What arrives is collected and sent every <see cref="Interval"/> as one message to each browser, holding just what it asked for,
/// rather than a message for every reading to every browser: with a few timers that's hundreds a second, each handled on the
/// browser's one thread.
/// </summary>
public sealed class RssiDistributionService : BackgroundService, IRssiConsumer
{
    /// <summary>How often what has arrived is sent. Browsers show live RSSI further behind now than this, so it isn't seen.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    private sealed class Subscriber(QueryModels.RssiSubscription wants)
    {
        public volatile QueryModels.RssiSubscription Wants = wants;
        // Only used by the send loop
        public Task Sending = Task.CompletedTask;
    }

    private readonly IHubContext<RssiHub> _hubContext;
    private readonly ILogger<RssiDistributionService> _logger;
    private readonly ConcurrentDictionary<string, Subscriber> _subscribers = new();
    private readonly object _lock = new();
    private List<QueryModels.RssiValue> _readings = new();
    private List<QueryModels.LaneDetectionStatus> _levels = new();
    private List<QueryModels.LanePeakDetected> _peaks = new();

    public RssiDistributionService(IHubContext<RssiHub> hubContext, ILogger<RssiDistributionService> logger)
    {
        _hubContext = hubContext;
        _logger = logger;
    }

    /// <summary>Replaces what the connection is sent.</summary>
    public void Subscribe(string connectionId, QueryModels.RssiSubscription? wants)
    {
        wants = wants == null ? QueryModels.RssiSubscription.None : wants with { Lanes = wants.Lanes ?? [] };
        if (wants.IsEmpty)
        {
            Unsubscribe(connectionId);
            return;
        }
        _subscribers.AddOrUpdate(connectionId, _ => new Subscriber(wants), (_, subscriber) =>
        {
            subscriber.Wants = wants;
            return subscriber;
        });
    }

    public void Unsubscribe(string connectionId) => _subscribers.TryRemove(connectionId, out _);

    public void HandleRssi(RssiValue value)
    {
        if (_subscribers.IsEmpty)
        {
            return;
        }
        lock (_lock)
        {
            _readings.Add(new QueryModels.RssiValue(value.TimerId, value.Lane, value.Rssi, value.HardwareTime, value.ClockEpoch, value.UtcTime));
        }
    }

    public void HandleLaneDetection(LaneDetectionState state)
    {
        if (_subscribers.IsEmpty)
        {
            return;
        }
        lock (_lock)
        {
            _levels.Add(ToQuery(state));
        }
    }

    public void HandleLanePeak(LanePeak peak)
    {
        if (_subscribers.IsEmpty)
        {
            return;
        }
        lock (_lock)
        {
            _peaks.Add(ToQuery(peak));
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    Send();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Couldn't send live RSSI");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Send()
    {
        List<QueryModels.RssiValue> readings;
        List<QueryModels.LaneDetectionStatus> levels;
        List<QueryModels.LanePeakDetected> peaks;
        lock (_lock)
        {
            readings = _readings;
            levels = _levels;
            peaks = _peaks;
            _readings = new();
            _levels = new();
            _peaks = new();
        }
        if (readings.Count == 0 && levels.Count == 0 && peaks.Count == 0)
        {
            return;
        }

        foreach ((string connectionId, Subscriber subscriber) in _subscribers)
        {
            // Still sending the last batch means the browser isn't keeping up: it misses this one rather than have them pile up
            if (!subscriber.Sending.IsCompleted)
            {
                continue;
            }
            QueryModels.RssiSubscription wants = subscriber.Wants;
            IReadOnlyList<QueryModels.RssiValue> theirReadings = wants.AllLanes ? readings : readings.Where(x => wants.IncludesReadings(x.Lane)).ToList();
            IReadOnlyList<QueryModels.LaneDetectionStatus> theirLevels = wants.Detection ? levels : [];
            IReadOnlyList<QueryModels.LanePeakDetected> theirPeaks = wants.Detection ? peaks : [];
            if (theirReadings.Count == 0 && theirLevels.Count == 0 && theirPeaks.Count == 0)
            {
                continue;
            }
            subscriber.Sending = SendAsync(connectionId, new QueryModels.RssiBatch(theirReadings, theirLevels, theirPeaks));
        }
    }

    private async Task SendAsync(string connectionId, QueryModels.RssiBatch batch)
    {
        try
        {
            await _hubContext.Clients.Client(connectionId).SendAsync("ReceiveRssiBatch", batch);
        }
        catch (Exception ex)
        {
            // Such as the connection closing; it's unsubscribed when it has
            _logger.LogDebug(ex, "Couldn't send live RSSI to {ConnectionId}", connectionId);
        }
    }

    public static QueryModels.LaneDetectionStatus ToQuery(LaneDetectionState state)
        => new(state.TimerId, state.Lane, (QueryModels.LaneActivity)state.Activity, state.IsLearning, state.IsManual, state.IsTesting,
            state.Empty, state.Floor, state.Noise, state.Movement, state.Typical, state.Entry, state.Exit, state.Peak, state.HardwareTime, state.ClockEpoch, state.UtcTime);

    public static QueryModels.LanePeakDetected ToQuery(LanePeak peak)
        => new(peak.TimerId, peak.Lane, (QueryModels.LanePeakVerdict)peak.Verdict, peak.PassUtcTime, peak.Duration, peak.Peak, peak.Floor, peak.Typical, peak.HardwareTime, peak.ClockEpoch);
}
