using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;
using NaeTime.Query.Abstractions.Projections;
using System.Collections.Concurrent;

namespace NaeTime.Reactions;

/// <summary>
/// Publishes <see cref="RacePilotDown"/> and <see cref="RacePilotRecovered"/> as running race pilots go down and get back in the air,
/// and <see cref="RaceAllPilotsDone"/> once no pilot is in the air. A pilot times out (goes down) when they go longer than their race
/// maximum lap time without a counted pass, with no event to react to, so each running race is checked at its next time out and
/// again whenever its pilots' timing changes.
/// </summary>
internal class RaceTimeoutNotifier(ILogger<RaceTimeoutNotifier> logger, IEventChannel eventChannel, IServiceScopeFactory scopeFactory) : BackgroundService
{
    // A little after the time out, so the race read then already has the pilot down.
    private static readonly TimeSpan _timeoutMargin = TimeSpan.FromMilliseconds(50);

    private readonly ConcurrentDictionary<Guid, RaceWatch> _watches = new();

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(
        eventChannel.On<RaceStarted>(started =>
        {
            RaceWatch watch = new(started.SessionId, started.SessionType, started.RaceId, CancellationTokenSource.CreateLinkedTokenSource(stoppingToken));
            if (_watches.TryAdd(started.RaceId, watch))
            {
                _ = WatchAsync(watch);
            }
            else
            {
                watch.Dispose();
            }
            return Task.CompletedTask;
        }, stoppingToken),
        eventChannel.On<PilotsTimingChanged>(changed =>
        {
            foreach (RaceWatch watch in _watches.Values.Where(x => x.SessionId == changed.SessionId))
            {
                watch.Wake();
            }
            return Task.CompletedTask;
        }, stoppingToken),
        eventChannel.On<RaceFinished>(finished => StopWatching(finished.RaceId), stoppingToken),
        eventChannel.On<RaceCancelled>(cancelled => StopWatching(cancelled.RaceId), stoppingToken));

    private Task StopWatching(Guid raceId)
    {
        if (_watches.TryGetValue(raceId, out RaceWatch? watch))
        {
            watch.Stop();
        }
        return Task.CompletedTask;
    }

    private async Task WatchAsync(RaceWatch watch)
    {
        CancellationToken token = watch.Token;
        HashSet<Guid> downPilots = new();
        bool allDone = false;
        try
        {
            while (!token.IsCancellationRequested)
            {
                OpenPracticeRace? race;
                using (IServiceScope scope = scopeFactory.CreateScope())
                {
                    race = await scope.ServiceProvider.GetRequiredService<ITimingQueryHandler>().GetRace(watch.RaceId);
                    if (race is null || race.Status is OpenPracticeRaceStatus.Finished or OpenPracticeRaceStatus.Cancelled)
                    {
                        return;
                    }

                    IPilotProjection pilots = scope.ServiceProvider.GetRequiredService<IPilotProjection>();
                    // Once the race is done, changes come from the marshal including held passes rather than pilots in the air, so only the
                    // pilots going down that made it done are called out.
                    bool isDone = race.AllPilotsDone;
                    foreach (OpenPracticeRacePilot pilot in race.Pilots)
                    {
                        // A down pilot passing the gate again (or a correction, such as adding a pass the timer missed) puts them back in the air.
                        if (!pilot.IsDown)
                        {
                            if (downPilots.Remove(pilot.PilotId) && !pilot.IsFinished && !isDone)
                            {
                                await eventChannel.PublishAsync(new RacePilotRecovered(watch.SessionId, watch.SessionType, race.RaceId, pilot.PilotId, GetPilotName(pilots, pilot.PilotId), (uint)pilot.LapsCompleted, race.LapCount), token);
                            }
                        }
                        else if (downPilots.Add(pilot.PilotId) && (!isDone || pilot.DownUtcTime <= race.DoneUtcTime))
                        {
                            await eventChannel.PublishAsync(new RacePilotDown(watch.SessionId, watch.SessionType, race.RaceId, pilot.PilotId, GetPilotName(pilots, pilot.PilotId), (uint)pilot.LapsCompleted, race.LapCount), token);
                        }
                    }
                }

                if (race.AllPilotsDone != allDone)
                {
                    allDone = race.AllPilotsDone;
                    if (allDone)
                    {
                        await eventChannel.PublishAsync(new RaceAllPilotsDone(watch.SessionId, watch.SessionType, race.RaceId, race.AllPilotsFinished), token);
                    }
                }

                DateTime? nextTimeout = race.Pilots
                    .Where(x => !x.IsFinished && !x.IsDown)
                    .Select(x => x.TimeoutUtcTime)
                    .Min();
                TimeSpan wait = nextTimeout.HasValue ? nextTimeout.Value - DateTime.UtcNow + _timeoutMargin : Timeout.InfiniteTimeSpan;
                if (race.Status == OpenPracticeRaceStatus.CountingDown || wait < TimeSpan.Zero)
                {
                    // Just short of the start, or the time out has only just passed: look again shortly.
                    wait = _timeoutMargin;
                }
                await watch.WaitAsync(wait);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to watch race {RaceId} for pilots timing out", watch.RaceId);
        }
        finally
        {
            if (_watches.TryRemove(new KeyValuePair<Guid, RaceWatch>(watch.RaceId, watch)))
            {
                watch.Dispose();
            }
        }
    }

    private static string? GetPilotName(IPilotProjection pilots, Guid pilotId)
    {
        Pilot? pilot = pilots.GetPilotById(pilotId);
        return pilot?.Callsign ?? pilot?.Firstname ?? pilot?.Lastname;
    }

    private sealed class RaceWatch(Guid sessionId, Events.Integration.Models.SessionType sessionType, Guid raceId, CancellationTokenSource cancellation) : IDisposable
    {
        private readonly SemaphoreSlim _wake = new(0, 1);

        public Guid SessionId => sessionId;
        public Events.Integration.Models.SessionType SessionType => sessionType;
        public Guid RaceId => raceId;
        public CancellationToken Token => cancellation.Token;

        /// <summary>Has the race checked again now rather than at its next time out.</summary>
        public void Wake()
        {
            try
            {
                _wake.Release();
            }
            catch (SemaphoreFullException)
            {
                // Already due to be checked.
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public async Task WaitAsync(TimeSpan timeout) => await _wake.WaitAsync(timeout, cancellation.Token);

        public void Stop()
        {
            try
            {
                cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public void Dispose()
        {
            cancellation.Dispose();
            _wake.Dispose();
        }
    }
}
