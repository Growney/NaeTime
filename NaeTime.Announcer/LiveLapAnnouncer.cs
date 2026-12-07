using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Announcer.Models;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Events.Integration.Models;
using System.Threading.Channels;

namespace NaeTime.Announcer;

/// <summary>
/// Announces live laps. Everything needed is carried on the events so no queries are made before speaking.
/// </summary>
public class LiveLapAnnouncer(ILogger<LiveLapAnnouncer> logger, IEventChannel eventChannel, Channel<Announcement> announcerChannel) : BackgroundService
{
    private static readonly uint[] _announcedLapRecords = { 1 };

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(
        AnnounceAsync<LiveLapStarted>(started => started.SessionType, AnnounceLapStarted, stoppingToken),
        AnnounceAsync<LiveLapCompleted>(completed => completed.SessionType, AnnounceLapCompleted, stoppingToken));

    private async Task AnnounceAsync<TEvent>(Func<TEvent, SessionType> getSessionType, Func<TEvent, ValueTask> announce, CancellationToken stoppingToken)
        where TEvent : notnull
    {
        await foreach (TEvent lapEvent in eventChannel.SubscribeAsync<TEvent>(stoppingToken))
        {
            try
            {
                if (getSessionType(lapEvent) != SessionType.OpenPractice)
                {
                    continue;
                }

                await announce(lapEvent);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Failed to announce {LapEvent}", lapEvent);
            }
        }
    }

    private static string GetLapCallout(TimeSpan timeSpan, int roundedTo = 3) => Math.Round(timeSpan.TotalSeconds, roundedTo).ToString("#.0" + String.Join("", Enumerable.Repeat("#", Math.Max(roundedTo - 1, 0))));

    private ValueTask AnnounceLapStarted(LiveLapStarted started)
    {
        if (string.IsNullOrEmpty(started.PilotName))
        {
            return ValueTask.CompletedTask;
        }

        return announcerChannel.WriteAsync(started.PilotName, started.SessionId, started.PilotId, started.TrackId, true);
    }

    private ValueTask AnnounceLapCompleted(LiveLapCompleted completed)
    {
        string? callout = completed.PilotName;
        if (string.IsNullOrEmpty(callout))
        {
            return ValueTask.CompletedTask;
        }

        LiveLapRecord? record = completed.Records
            .Where(record => _announcedLapRecords.Contains(record.LapCount))
            .MaxBy(record => record.LapCount);

        string announcement = record switch
        {
            null => $"{callout} {GetLapCallout(completed.Duration)}",
            { LapCount: 1, IsSessionRecord: true } => $"Single Lap Record, {callout}, {GetLapCallout(record.Record)}",
            { LapCount: 1 } => $"Single Lap PB, {callout}, {GetLapCallout(record.Record)}",
            { IsSessionRecord: true } => $"{record.LapCount} lap record, {callout}, {GetLapCallout(record.Record)}",
            _ => $"{record.LapCount} Lap PB, {callout}, {GetLapCallout(record.Record)}",
        };

        return announcerChannel.WriteAsync(announcement, completed.SessionId, completed.PilotId, completed.TrackId, true);
    }
}
