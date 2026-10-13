using Microsoft.Extensions.Hosting;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.ImmersionRC.Abstractions;
using NaeTime.Hardware.ImmersionRC.Models;

namespace NaeTime.Hardware.ImmersionRC;

internal class ImmersionRCLapRFLaneConfigurationResyncBackgroundService(IEventChannel eventChannel, ILapRFConnectionProvider lapRFConnectionProvider, IImmersionRCLapRFCommandHandler immersionRCLapRFCommandHandler) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (ImmersionRCLapRFLaneConfigurationResyncRequested resync in eventChannel.SubscribeAsync<ImmersionRCLapRFLaneConfigurationResyncRequested>(stoppingToken))
        {
            await HandleResync(resync.TimerId);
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
            await immersionRCLapRFCommandHandler.ConfirmLaneSetup(timerId, laneConfiguration.Lane, laneConfiguration.IsEnabled, laneConfiguration.BandId, laneConfiguration.FrequencyInMhz, laneConfiguration.Threshold, laneConfiguration.Gain);
        }
    }
}
