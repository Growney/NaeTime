using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Announcer.Models;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;
using NaeTime.Query.Abstractions.Projections;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Channels;

namespace NaeTime.Announcer;

public class LiveDetectionAssignedToPilotAnnouncer(ILogger<LiveDetectionAssignedToPilotAnnouncer> logger, IEventChannel eventChannel, Channel<Announcement> announcerChannel, IPilotQueryHandler pilotQueryHandler, ITimingQueryHandler timingQueryHandler) : BackgroundService
{
    private static readonly uint[] _announcedLapRecords = { 1 };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var assignedDetection in eventChannel.SubscribeAsync<LiveDetectionAssignedToPilot>(stoppingToken))
        {
            try
            {
                await (assignedDetection.SessionType switch
                {
                    Events.Integration.Models.SessionType.OpenPractice => HandleOpenPracticeDetection(assignedDetection.SessionId, assignedDetection.TrackId, assignedDetection.DetectionId, assignedDetection.PilotId),
                    _ => Task.CompletedTask
                });
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Failed to announce {Detection}", assignedDetection);
            }
        }
    }
    private async Task<string?> GetPilotCallout(Guid pilotId)
    {
        Pilot? pilot = await pilotQueryHandler.GetPilotById(pilotId);
        return pilot?.Callsign ?? pilot?.Firstname ?? pilot?.Lastname;
    }
    private static string GetLapCallout(TimeSpan timeSpan, int roundedTo = 3) => Math.Round(timeSpan.TotalSeconds, roundedTo).ToString("#.0" + String.Join("", Enumerable.Repeat("#", Math.Max(roundedTo - 1, 0))));

    private async Task HandleOpenPracticeDetection(Guid sessionId, Guid trackId, Guid detectionId, Guid pilotId)
    {
        string? callout = await GetPilotCallout(pilotId);
        if (string.IsNullOrEmpty(callout))
        {
            return;
        }

        SessionTimingInformation? timingInfo = await timingQueryHandler.GetTimingInformation(sessionId, trackId);

        if (timingInfo is null)
        {
            return;
        }

        // Split detectors only time sections of the lap, they are never announced.
        if (timingInfo.IsSplitOnlyDetection(pilotId, detectionId))
        {
            return;
        }

        if (!timingInfo.PilotLapGroups.TryGetValue(pilotId, out IEnumerable<IEnumerable<OpenPracticeLap>>? lapGroups))
        {
            return;
        }

        OpenPracticeLap? detectionFinalisedLap = lapGroups.SelectMany(x => x).Where(lap => lap.EndDetection.Id == detectionId).FirstOrDefault();

        if (detectionFinalisedLap is null)
        {
            await announcerChannel.WriteAsync(callout, sessionId, pilotId, trackId, true);
            return;
        }

        IEnumerable<OpenPracticeLapRecord> includedInLapRecords = Enumerable.Empty<OpenPracticeLapRecord>();
        if (timingInfo.PilotLapRecords.TryGetValue(pilotId, out IDictionary<uint, OpenPracticeLapRecord>? pilotLapRecords))
        {
            includedInLapRecords = pilotLapRecords.Values.Where(record => _announcedLapRecords.Contains(record.LapCount) && record.IncludedLaps.Last().EndDetection.Id == detectionId);
        }

        if (!includedInLapRecords.Any())
        {
            await announcerChannel.WriteAsync($"{callout} {GetLapCallout(detectionFinalisedLap.Duration)}", sessionId, pilotId, trackId, true);
            return;
        }

        uint highestLapCount = includedInLapRecords.Max(record => record.LapCount);
        OpenPracticeLapRecord record = includedInLapRecords.First(x => x.LapCount == highestLapCount);

        IEnumerable<OpenPracticeLapRecord> sessionLapRecords = timingInfo.SessionLapRecords[highestLapCount];
        bool isBestOverall = record.Record == sessionLapRecords.Min(r => r.Record);

        if (highestLapCount == 1)
        {
            if (isBestOverall)
            {
                await announcerChannel.WriteAsync($"Single Lap Record, {callout}, {GetLapCallout(record.Record)}", sessionId, pilotId, trackId, true);
            }
            else
            {
                await announcerChannel.WriteAsync($"Single Lap PB, {callout}, {GetLapCallout(record.Record)}", sessionId, pilotId, trackId, true);
            }
        }
        else
        {
            if (isBestOverall)
            {
                await announcerChannel.WriteAsync($"{highestLapCount} lap record, {callout}, {GetLapCallout(record.Record)}", sessionId, pilotId, trackId, true);
            }
            else
            {
                await announcerChannel.WriteAsync($"{highestLapCount} Lap PB, {callout}, {GetLapCallout(record.Record)}", sessionId, pilotId, trackId, true);
            }
        }
    }
}
