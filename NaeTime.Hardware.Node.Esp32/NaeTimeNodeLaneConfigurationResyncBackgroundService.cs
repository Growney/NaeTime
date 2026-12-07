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

        IEnumerable<NaeTimeNodeLaneConfiguration> timerConfigurations = await connection.GetAllLaneConfigurations();
        foreach (NaeTimeNodeLaneConfiguration laneConfiguration in timerConfigurations)
        {
            await commandHandler.ConfirmLaneSetup(timerId, laneConfiguration.Lane, laneConfiguration.IsEnabled, laneConfiguration.BandId, laneConfiguration.FrequencyInMhz, laneConfiguration.EntryThreshold, laneConfiguration.ExitThreshold);
            await commandHandler.ConfirmLanePassColour(timerId, laneConfiguration.Lane, laneConfiguration.PassColour);
        }

        // Read after the lanes so firmware that predates node configuration (and never replies) doesn't hold up the lane resync
        NaeTimeNodeConfiguration? nodeConfiguration = await connection.GetNodeConfiguration();
        if (nodeConfiguration != null)
        {
            await commandHandler.ConfirmAdcAttenuation(timerId, nodeConfiguration.AdcAttenuation);
        }
    }
}
