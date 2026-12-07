using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Announcer.Abstractions;
using NaeTime.Announcer.Models;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Threading.Channels;

namespace NaeTime.Announcer;

/// <summary>
/// Calls out impromptu races: the line up and time to the start, a countdown ending in a tone for each of the final
/// seconds and a start tone, a tone for each pilot's whole shot, each pilot's name and laps remaining as they complete a lap (and again when
/// a marshal invalidates one of their detections), each pilot that goes down or gets back in the air, when no pilot is left in the air, and the result
/// once the marshal has reviewed and completed the race.
/// <para>
/// The countdown tones bypass the speech queue and are timed against the monotonic clock so the start tone is heard
/// when the race actually starts. Speech is held back over the final count so nothing talks over it.
/// </para>
/// </summary>
public class RaceAnnouncer(ILogger<RaceAnnouncer> logger, IEventChannel eventChannel, Channel<Announcement> announcerChannel, ITonePlayer tonePlayer, AnnouncerQuietPeriod quietPeriod) : BackgroundService
{
    private const int FinalCountdownSeconds = 5;

    // Times before the start worth calling out, longest first.
    private static readonly TimeSpan[] _countdownCallouts =
    [
        TimeSpan.FromMinutes(10),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(4),
        TimeSpan.FromMinutes(3),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(1),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(10),
    ];

    // Speech is held back from shortly before the final count until shortly after the start tone.
    private static readonly TimeSpan _quietBeforeFinalCountdown = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan _quietAfterStart = TimeSpan.FromSeconds(1.5);
    // A countdown callout queued behind other speech is dropped rather than spoken this late.
    private static readonly TimeSpan _calloutLateness = TimeSpan.FromSeconds(2);
    // Time callouts too close to the setup callout would just repeat its time to start.
    private static readonly TimeSpan _minimumGapAfterSetup = TimeSpan.FromSeconds(10);
    // The time to start isn't called out when a scheduled time callout follows this soon after.
    private static readonly TimeSpan _minimumGapBeforeCallout = TimeSpan.FromSeconds(5);
    private const string TimeToStartLeadIn = "Starting in";
    // A tone this late is no longer marking the second it's meant to, so it's skipped. The start tone is always played.
    private static readonly TimeSpan _maximumToneLateness = TimeSpan.FromMilliseconds(250);
    // Task.Delay can wake ~15ms late on Windows, so precise waits sleep until this close to the deadline then spin.
    private static readonly TimeSpan _spinWindow = TimeSpan.FromMilliseconds(30);
    // A rough speaking rate, used to check a callout can finish before the final count.
    private static readonly TimeSpan _estimatedTimePerWord = TimeSpan.FromMilliseconds(400);

    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _countdowns = new();

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(
        HandleAsync<RaceCountdownStarted>(started =>
        {
            CancellationTokenSource countdown = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            _countdowns[started.RaceId] = countdown;
            _ = RunCountdownAsync(started, countdown);
            return ValueTask.CompletedTask;
        }, stoppingToken),
        HandleAsync<RaceCancelled>(cancelled =>
        {
            StopCountdown(cancelled.RaceId);
            return AnnounceAsync("Race cancelled", cancelled.SessionId);
        }, stoppingToken),
        HandleAsync<RaceHoleshot>(holeshot =>
        {
            tonePlayer.Play(RaceTone.Holeshot);
            return ValueTask.CompletedTask;
        }, stoppingToken),
        HandleAsync<RaceLapCompleted>(AnnounceLapAsync, stoppingToken),
        HandleAsync<RaceDetectionValidityChanged>(AnnounceDetectionValidityChangedAsync, stoppingToken),
        HandleAsync<RacePilotDown>(down => AnnouncePilotAsync(down.PilotName, "down", down.SessionId, down.PilotId), stoppingToken),
        HandleAsync<RacePilotRecovered>(recovered => AnnouncePilotAsync(recovered.PilotName, "back in", recovered.SessionId, recovered.PilotId), stoppingToken),
        HandleAsync<RaceAllPilotsDone>(allDone => AnnounceAsync(allDone.AllFinished ? "All pilots finished" : "All pilots done", allDone.SessionId), stoppingToken),
        HandleAsync<RaceFinished>(AnnounceResultAsync, stoppingToken));

    private async Task HandleAsync<TEvent>(Func<TEvent, ValueTask> handle, CancellationToken stoppingToken)
        where TEvent : notnull
    {
        await foreach (TEvent raceEvent in eventChannel.SubscribeAsync<TEvent>(stoppingToken))
        {
            try
            {
                await handle(raceEvent);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Failed to announce {RaceEvent}", raceEvent);
            }
        }
    }

    private void StopCountdown(Guid raceId)
    {
        if (_countdowns.TryRemove(raceId, out CancellationTokenSource? countdown))
        {
            countdown.Cancel();
            countdown.Dispose();
        }
    }

    private async Task RunCountdownAsync(RaceCountdownStarted started, CancellationTokenSource countdown)
    {
        CancellationToken token = countdown.Token;
        // The start is converted to the monotonic clock once, so the countdown can't be thrown out by the wall clock being adjusted.
        long startTimestamp = Stopwatch.GetTimestamp() + ToTimestampTicks(started.StartUtcTime - DateTime.UtcNow);
        bool isQuiet = false;
        try
        {
            TimeSpan untilStart = Remaining(startTimestamp);
            if (untilStart <= TimeSpan.Zero)
            {
                return;
            }

            TimeSpan finalCountdown = TimeSpan.FromSeconds(FinalCountdownSeconds);
            DateTime quietFromUtc = started.StartUtcTime - finalCountdown - _quietBeforeFinalCountdown;

            List<TimeSpan> callouts = _countdownCallouts.Where(x => x > finalCountdown && x <= untilStart - _minimumGapAfterSetup).ToList();

            string? setupCallout = BuildSetupCallout(started, quietFromUtc - DateTime.UtcNow);
            if (setupCallout is not null)
            {
                await AnnounceAsync(setupCallout, started.SessionId, quietFromUtc);
            }

            // Queued straight after the line up but only worked out when it's about to be spoken, so the time is right however long the line up took.
            await AnnounceAsync(string.Empty, started.SessionId, quietFromUtc, getMessageWhenSpoken: () => BuildTimeToStartCallout(startTimestamp, callouts));

            foreach (TimeSpan callout in callouts)
            {
                await WaitUntilAsync(startTimestamp - ToTimestampTicks(callout), token);
                await AnnounceAsync(FormatDuration(callout), started.SessionId, started.StartUtcTime - callout + _calloutLateness);
            }

            await WaitUntilAsync(startTimestamp - ToTimestampTicks(finalCountdown + _quietBeforeFinalCountdown), token);
            quietPeriod.HoldUntil(started.StartUtcTime + _quietAfterStart);
            isQuiet = true;

            for (int second = FinalCountdownSeconds; second >= 0; second--)
            {
                // Played early by the output latency so the tone is heard on the second rather than started on it.
                long toneTimestamp = startTimestamp - ToTimestampTicks(TimeSpan.FromSeconds(second) + tonePlayer.OutputLatency);
                await WaitPreciselyUntilAsync(toneTimestamp, token);

                if (second == 0)
                {
                    tonePlayer.Play(RaceTone.Start);
                }
                else if (-Remaining(toneTimestamp) <= _maximumToneLateness)
                {
                    tonePlayer.Play(RaceTone.Countdown);
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (isQuiet)
            {
                quietPeriod.Release();
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Race {RaceId} countdown failed", started.RaceId);
            if (isQuiet)
            {
                quietPeriod.Release();
            }
        }
        finally
        {
            if (_countdowns.TryRemove(new KeyValuePair<Guid, CancellationTokenSource>(started.RaceId, countdown)))
            {
                countdown.Dispose();
            }
        }
    }

    /// <summary>
    /// The line up, e.g. "Race, 3 laps. Bob, R1. Alice, F4". The time to the start follows separately.
    /// When the countdown is too short to say it all before the final count, the shorter version is used.
    /// </summary>
    private static string? BuildSetupCallout(RaceCountdownStarted started, TimeSpan availableTime)
    {
        string laps = started.LapCount == 1 ? "1 lap" : $"{started.LapCount} laps";
        List<string> pilots = started.Lanes
            .Where(x => !string.IsNullOrWhiteSpace(x.PilotName))
            .Select(x => $"{x.PilotName}, {x.FrequencyName ?? $"{x.FrequencyInMHz} megahertz"}")
            .ToList();

        string[] candidates =
        [
            $"Race, {laps}. {string.Join(". ", pilots)}",
            $"Race, {laps}",
        ];

        return candidates.FirstOrDefault(x => EstimateSpeakingTime(x) <= availableTime);
    }

    /// <summary>
    /// e.g. "Starting in 23 seconds", for the moment the number is heard. Skipped when a scheduled time callout is
    /// about to say much the same thing, or there's no longer time to say it before the final count.
    /// </summary>
    private static string? BuildTimeToStartCallout(long startTimestamp, IEnumerable<TimeSpan> scheduledCallouts)
    {
        // The number is heard after "Starting in" has been said.
        TimeSpan untilStart = Remaining(startTimestamp) - EstimateSpeakingTime(TimeToStartLeadIn);
        TimeSpan latestUsefulTime = TimeSpan.FromSeconds(FinalCountdownSeconds) + _quietBeforeFinalCountdown + EstimateSpeakingTime($"{TimeToStartLeadIn} 10 seconds");

        if (untilStart <= latestUsefulTime || scheduledCallouts.Any(x => x < untilStart && untilStart - x < _minimumGapBeforeCallout))
        {
            return null;
        }

        return $"{TimeToStartLeadIn} {FormatDuration(RoundToSecond(untilStart))}";
    }

    /// <summary>
    /// The laps the pilot has left, e.g. "Bob, 2 laps remaining", or "Bob, done" for the lap that finishes their race. The count
    /// only includes valid passes, so it goes back up when a detection is invalidated. Laps past the race's lap count are called
    /// out with how many the pilot is over, e.g. "Bob, 2 extra laps", so a false detection that put a pilot ahead can be heard.
    /// </summary>
    private ValueTask AnnounceLapAsync(RaceLapCompleted lap)
    {
        if (string.IsNullOrWhiteSpace(lap.PilotName))
        {
            return ValueTask.CompletedTask;
        }

        string progress = lap.ExtraLaps switch
        {
            0 => FormatLapsRemaining(lap.LapsRemaining),
            1 => "1 extra lap",
            uint extraLaps => $"{extraLaps} extra laps",
        };
        return AnnounceAsync($"{lap.PilotName}, {progress}", lap.SessionId, pilotId: lap.PilotId);
    }

    /// <summary>
    /// e.g. "Invalid detection, Bob, 2 laps remaining", with the pilot's laps left once the detection no longer counts.
    /// </summary>
    private ValueTask AnnounceDetectionValidityChangedAsync(RaceDetectionValidityChanged changed)
    {
        if (string.IsNullOrWhiteSpace(changed.PilotName))
        {
            return ValueTask.CompletedTask;
        }

        string change = changed.IsValid ? "Valid detection" : "Invalid detection";
        return AnnounceAsync($"{change}, {changed.PilotName}, {FormatLapsRemaining(changed.LapsRemaining)}", changed.SessionId, pilotId: changed.PilotId);
    }

    /// <summary>
    /// e.g. "Bob, down" for a pilot that timed out (crashed or landed) or had their pack ended before finishing, and "Bob, back in"
    /// when they're back in the air.
    /// </summary>
    private ValueTask AnnouncePilotAsync(string? pilotName, string status, Guid sessionId, Guid pilotId)
    {
        if (string.IsNullOrWhiteSpace(pilotName))
        {
            return ValueTask.CompletedTask;
        }

        return AnnounceAsync($"{pilotName}, {status}", sessionId, pilotId: pilotId);
    }

    private static string FormatLapsRemaining(uint lapsRemaining) => lapsRemaining switch
    {
        0 => "done",
        1 => "1 lap remaining",
        _ => $"{lapsRemaining} laps remaining",
    };

    /// <summary>
    /// The running order with each pilot's total race time, e.g.
    /// "3 lap race done. First, Bob, 45.23. Second, Alice, 1 minute 2.5. Third, Carl, did not finish".
    /// </summary>
    private ValueTask AnnounceResultAsync(RaceFinished finished)
    {
        StringBuilder result = new($"{finished.LapCount} lap race done");
        foreach (RaceResult pilot in finished.Results.Where(x => !string.IsNullOrWhiteSpace(x.PilotName)))
        {
            result.Append($". {FormatPosition(pilot.Position)}, {pilot.PilotName}, ");
            result.Append(pilot.Finished && pilot.RaceTime.HasValue ? FormatRaceTime(pilot.RaceTime.Value) : "did not finish");
        }

        return AnnounceAsync(result.ToString(), finished.SessionId);
    }

    /// <summary>
    /// Seconds to two decimal places, e.g. "45.23", with minutes said separately once over a minute, e.g. "1 minute 2.5".
    /// </summary>
    private static string FormatRaceTime(TimeSpan raceTime)
    {
        double totalSeconds = Math.Round(raceTime.TotalSeconds, 2);
        int minutes = (int)(totalSeconds / 60);
        string seconds = (totalSeconds - minutes * 60).ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture);

        return minutes switch
        {
            0 => seconds,
            1 => $"1 minute {seconds}",
            _ => $"{minutes} minutes {seconds}",
        };
    }

    private ValueTask AnnounceAsync(string message, Guid sessionId, DateTime? expiresUtc = null, Guid? pilotId = null, Func<string?>? getMessageWhenSpoken = null)
    {
        Dictionary<string, object> data = new()
        {
            { DataKeys.SessionId, sessionId },
            { DataKeys.IsLive, true },
        };
        if (pilotId.HasValue)
        {
            data[DataKeys.PilotId] = pilotId.Value;
        }

        return announcerChannel.Writer.WriteAsync(new Announcement(message, data, expiresUtc, getMessageWhenSpoken));
    }

    private static TimeSpan EstimateSpeakingTime(string text)
        => _estimatedTimePerWord * text.Split([' ', '.', ','], StringSplitOptions.RemoveEmptyEntries).Length;

    private static TimeSpan RoundToSecond(TimeSpan duration) => TimeSpan.FromSeconds(Math.Round(duration.TotalSeconds));

    private static string FormatDuration(TimeSpan duration)
    {
        int minutes = (int)duration.TotalMinutes;
        int seconds = duration.Seconds;

        string minuteText = minutes == 1 ? "1 minute" : $"{minutes} minutes";
        string secondText = seconds == 1 ? "1 second" : $"{seconds} seconds";

        return (minutes, seconds) switch
        {
            (0, _) => secondText,
            (_, 0) => minuteText,
            _ => $"{minuteText} {secondText}",
        };
    }

    private static string FormatPosition(int position) => position switch
    {
        1 => "First",
        2 => "Second",
        3 => "Third",
        4 => "Fourth",
        5 => "Fifth",
        6 => "Sixth",
        7 => "Seventh",
        8 => "Eighth",
        _ => $"Position {position}",
    };

    private static long ToTimestampTicks(TimeSpan duration) => (long)(duration.TotalSeconds * Stopwatch.Frequency);

    private static TimeSpan Remaining(long timestamp) => TimeSpan.FromSeconds((timestamp - Stopwatch.GetTimestamp()) / (double)Stopwatch.Frequency);

    private static async Task WaitUntilAsync(long timestamp, CancellationToken token)
    {
        TimeSpan remaining = Remaining(timestamp);
        if (remaining > TimeSpan.Zero)
        {
            await Task.Delay(remaining, token);
        }
    }

    private static async Task WaitPreciselyUntilAsync(long timestamp, CancellationToken token)
    {
        TimeSpan remaining = Remaining(timestamp);
        if (remaining > _spinWindow)
        {
            await Task.Delay(remaining - _spinWindow, token);
        }

        while (Stopwatch.GetTimestamp() < timestamp)
        {
            token.ThrowIfCancellationRequested();
            Thread.SpinWait(20);
        }
    }
}
