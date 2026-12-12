using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.ImmersionRC.Abstractions;
using NaeTime.Hardware.ImmersionRC.Models;

namespace NaeTime.Hardware.ImmersionRC;

internal class ImmersionRCLapRFLaneConfigurationResyncBackgroundService(ILogger<ImmersionRCLapRFLaneConfigurationResyncBackgroundService> logger, IEventChannel eventChannel, ILapRFConnectionProvider lapRFConnectionProvider, IImmersionRCLapRFCommandHandler immersionRCLapRFCommandHandler) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (ImmersionRCLapRFLaneConfigurationResyncRequested resync in eventChannel.SubscribeAsync<ImmersionRCLapRFLaneConfigurationResyncRequested>(stoppingToken))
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
        ILapRFConnection? connection = lapRFConnectionProvider.GetLapRFConnection(timerId);
        if (connection == null || !connection.IsConnected)
        {
            return;
        }

        IEnumerable<LapRFLaneConfiguration> timerConfigurations = await connection.GetAllLaneConfigurations();
        foreach (LapRFLaneConfiguration laneConfiguration in timerConfigurations)
        {
            await immersionRCLapRFCommandHandler.ConfirmLaneSettings(timerId, laneConfiguration.Lane, new LapRFLaneSettings(
                laneConfiguration.IsEnabled,
                new LaneFrequency(laneConfiguration.BandId, laneConfiguration.FrequencyInMhz),
                laneConfiguration.Gain,
                laneConfiguration.Threshold));
        }
    }
}
