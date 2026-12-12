using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.Node.Esp32.Abstractions;

namespace NaeTime.Hardware.Node.Esp32;

internal class NaeTimeNodeLaneConfigurationResyncBackgroundService(ILogger<NaeTimeNodeLaneConfigurationResyncBackgroundService> logger, IEventChannel eventChannel, INodeConnectionProvider connectionProvider, INaeTimeNodeCommandHandler commandHandler) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (NaeTimeNodeLaneConfigurationResyncRequested resync in eventChannel.SubscribeAsync<NaeTimeNodeLaneConfigurationResyncRequested>(stoppingToken))
        {
            try
            {
                await HandleResync(resync.TimerId);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Failed to handle {Request}", resync);
            }
        }
    }

    private async Task HandleResync(Guid timerId)
    {
        INodeConnection? connection = connectionProvider.GetNodeConnection(timerId);
        if (connection == null || !connection.IsConnected)
        {
            return;
        }

        // The lane count can change between connections (modules reconfigured on the node),
        // so check it first: the lanes it reports below must exist. Older firmware doesn't
        // reply, and keeps the lane count it was added with.
        NaeTimeNodeModuleConfiguration? moduleConfiguration = await connection.GetModuleConfiguration();
        if (moduleConfiguration != null && moduleConfiguration.LaneCount > 0)
        {
            logger.LogInformation("Node {TimerId} has {LaneCount} lanes (lanes per module: {LanesPerModule})", timerId, moduleConfiguration.LaneCount, string.Join(",", moduleConfiguration.LanesPerModule));
            await commandHandler.ConfirmLaneCount(timerId, moduleConfiguration.LaneCount);
        }

        IEnumerable<NaeTimeNodeLaneConfiguration> timerConfigurations = await connection.GetAllLaneConfigurations();

        // Read before the lanes are confirmed so each lane is confirmed once with everything it has. Firmware that predates
        // automatic detection doesn't reply, so its lanes are confirmed after a short wait.
        IReadOnlyList<NaeTimeNodeLaneDetection>? detections = await connection.GetLaneDetections();

        foreach (NaeTimeNodeLaneConfiguration laneConfiguration in timerConfigurations)
        {
            NodeDetectionSettings? detection = detections?.FirstOrDefault(x => x.Lane == laneConfiguration.Lane)?.Settings;
            await commandHandler.ConfirmLaneSettings(timerId, laneConfiguration.Lane, new NodeLaneSettings(
                laneConfiguration.IsEnabled,
                new LaneFrequency(laneConfiguration.BandId, laneConfiguration.FrequencyInMhz),
                laneConfiguration.EntryThreshold,
                laneConfiguration.ExitThreshold,
                laneConfiguration.PassColour,
                detection));
        }

        // Read after the lanes so firmware that predates node configuration (and never replies) doesn't hold up the lane resync
        NaeTimeNodeConfiguration? nodeConfiguration = await connection.GetNodeConfiguration();
        if (nodeConfiguration != null)
        {
            await commandHandler.ConfirmAdcAttenuation(timerId, nodeConfiguration.AdcAttenuation);
        }
    }
}
