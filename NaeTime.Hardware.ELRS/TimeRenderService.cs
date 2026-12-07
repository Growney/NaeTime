using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.ELRS.Abstractions;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;
using System.Diagnostics.Tracing;

namespace NaeTime.Hardware.ELRS;

internal class TimeRenderService : BackgroundService
{
    private readonly IBackpackConnectorProvider _backpackConnectorProvider;
    private readonly IHardwareQueryHandler _hardwareQueryHandler;
    private readonly IPilotQueryHandler _pilotQueryHandler;
    private readonly ITimingQueryHandler _openPracticeQueryHandler;
    private readonly IEventChannel _eventChannel;
    private readonly ILogger<TimeRenderService> _logger;

    public TimeRenderService(IBackpackConnectorProvider backpackConnectorProvider, IHardwareQueryHandler hardwareQueryHandler, IPilotQueryHandler pilotQueryHandler, ITimingQueryHandler openPracticeQueryHandler, IEventChannel eventChannel, ILogger<TimeRenderService> logger)
    {
        _backpackConnectorProvider = backpackConnectorProvider ?? throw new ArgumentNullException(nameof(backpackConnectorProvider));
        _hardwareQueryHandler = hardwareQueryHandler ?? throw new ArgumentNullException(nameof(hardwareQueryHandler));
        _pilotQueryHandler = pilotQueryHandler ?? throw new ArgumentNullException(nameof(pilotQueryHandler));
        _openPracticeQueryHandler = openPracticeQueryHandler ?? throw new ArgumentNullException(nameof(openPracticeQueryHandler));
        _eventChannel = eventChannel ?? throw new ArgumentNullException(nameof(eventChannel));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var assignedDetection in _eventChannel.SubscribeAsync<LiveDetectionAssignedToPilot>(stoppingToken))
        {
            try
            {
                await (assignedDetection.SessionType switch
                {
                    Events.Integration.Models.SessionType.OpenPractice => TriggerLap(assignedDetection.SessionId, assignedDetection.TrackId, assignedDetection.PilotId, assignedDetection.DetectionId),
                    _ => Task.CompletedTask
                });
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Failed to render lap time on backpack OSD for {Detection}", assignedDetection);
            }
        }
    }


    private async Task TriggerLap(Guid sessionId, Guid trackId, Guid pilotId, Guid detectionId)
    {
        byte[]? uid = await _pilotQueryHandler.GetPilotBindingPhrase(pilotId);

        if (uid is null)
        {
            return;
        }

        SessionTimingInformation? timingInfo = await _openPracticeQueryHandler.GetTimingInformation(sessionId, trackId);

        if (timingInfo is null)
        {
            return;
        }

        // Split detections don't start or finish a lap so there's nothing to render.
        if (timingInfo.IsSplitOnlyDetection(pilotId, detectionId))
        {
            return;
        }

        if (!timingInfo.PilotLapGroups.TryGetValue(pilotId, out IEnumerable<IEnumerable<OpenPracticeLap>>? lapGroups))
        {
            return;
        }

        OpenPracticeLap? completedLap = lapGroups.SelectMany(x => x).Where(lap => lap.EndDetection.Id == detectionId).FirstOrDefault();

        IEnumerable<SerialELRSBackpackInterface> backpacks = await _hardwareQueryHandler.GetAllSerialELRSBackpackInterfaces();
        if (completedLap is null)
        {
            foreach (SerialELRSBackpackInterface backpack in backpacks)
            {
                IBackpackConnector? connector = _backpackConnectorProvider.GetBackpackConnector(backpack.Id);

                if (connector is null || !connector.IsConnected)
                {
                    continue;
                }

                await connector.SetOSDElement(uid, $"Lap Started", 1, 20, TimeSpan.FromSeconds(5));
            }
            return;
        }

        IEnumerable<OpenPracticeLap> lapGroup = lapGroups.FirstOrDefault(x => x.Select(openPracticeLap => openPracticeLap.EndDetection.Id).Contains(detectionId)) ?? Enumerable.Empty<OpenPracticeLap>();

        IEnumerable<OpenPracticeLap> filteredLaps = lapGroup.Reverse().Take(3);

        double totalTime = lapGroup.Sum(x => x.Duration.TotalSeconds);
        double totalLapsCount = lapGroup.Count();

        double filteredTime = filteredLaps.Sum(x => x.Duration.TotalSeconds);
        double filteredLapsCount = filteredLaps.Count();

        foreach (SerialELRSBackpackInterface backpack in backpacks)
        {
            IBackpackConnector? connector = _backpackConnectorProvider.GetBackpackConnector(backpack.Id);

            if (connector is null || !connector.IsConnected)
            {
                continue;
            }

            await connector.SetOSDElement(uid, $"Lap:{Math.Round(completedLap.Duration.TotalSeconds, 2)}", 1, 20, TimeSpan.FromSeconds(5));
            await connector.SetOSDElement(uid, $"C:{filteredLapsCount}/{Math.Round(filteredTime,2)} T:{totalLapsCount}/{Math.Round(totalTime, 2)}", 0, 16, TimeSpan.FromSeconds(5));
        }
    }
}
