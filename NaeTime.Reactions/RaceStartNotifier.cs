using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using System.Collections.Concurrent;

namespace NaeTime.Reactions;

/// <summary>
/// Publishes <see cref="RaceStarted"/> when a race's countdown runs out. The race start breaks each race pilot's timing,
/// so their timing is published as changed at the same time.
/// </summary>
internal class RaceStartNotifier(ILogger<RaceStartNotifier> logger, IEventChannel eventChannel) : BackgroundService
{
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _countdowns = new();

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(
        eventChannel.On<RaceCountdownStarted>(started =>
        {
            CancellationTokenSource countdown = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            _countdowns[started.RaceId] = countdown;
            _ = NotifyAtStartAsync(started, countdown);
            return Task.CompletedTask;
        }, stoppingToken),
        eventChannel.On<RaceCancelled>(cancelled =>
        {
            if (_countdowns.TryRemove(cancelled.RaceId, out CancellationTokenSource? countdown))
            {
                countdown.Cancel();
                countdown.Dispose();
            }
            return Task.CompletedTask;
        }, stoppingToken));

    private async Task NotifyAtStartAsync(RaceCountdownStarted started, CancellationTokenSource countdown)
    {
        try
        {
            TimeSpan untilStart = started.StartUtcTime - DateTime.UtcNow;
            if (untilStart > TimeSpan.Zero)
            {
                await Task.Delay(untilStart, countdown.Token);
            }

            await eventChannel.PublishAsync(new RaceStarted(started.SessionId, started.SessionType, started.TrackId, started.RaceId), countdown.Token);
            foreach (RaceLaneDetails lane in started.Lanes)
            {
                await eventChannel.PublishAsync(new PilotsTimingChanged(started.SessionId, started.SessionType, started.TrackId, lane.PilotId), countdown.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to notify the start of race {RaceId}", started.RaceId);
        }
        finally
        {
            if (_countdowns.TryRemove(new KeyValuePair<Guid, CancellationTokenSource>(started.RaceId, countdown)))
            {
                countdown.Dispose();
            }
        }
    }
}
