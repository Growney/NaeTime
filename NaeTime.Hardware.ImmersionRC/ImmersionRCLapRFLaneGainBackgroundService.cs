using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.ImmersionRC.Abstractions;
using NaeTime.Hardware.ImmersionRC.Models;

namespace NaeTime.Hardware.ImmersionRC;

internal class ImmersionRCLapRFLaneGainBackgroundService(ILogger<ImmersionRCLapRFLaneGainBackgroundService> logger, IEventChannel eventChannel, ILapRFConnectionProvider lapRFConnectionProvider, IImmersionRCLapRFCommandHandler immersionRCLapRFCommandHandler) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (ImmersionRCLapRFLaneGainChangeRequested request in eventChannel.SubscribeAsync<ImmersionRCLapRFLaneGainChangeRequested>(stoppingToken))
        {
            try
            {
                await HandleGainRequest(request.TimerId, request.Lane, request.Gain);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Failed to handle {Request}", request);
            }
        }
    }

    private async Task HandleGainRequest(Guid timerId, byte lane, ushort gain)
    {
        ILapRFConnection? connection = lapRFConnectionProvider.GetLapRFConnection(timerId);
        if (connection == null)
        {
            await immersionRCLapRFCommandHandler.FailLaneGainConfiguration(timerId, lane, gain, "No connection found for the specified TimerId");
            return;
        }

        if (!connection.IsConnected)
        {
            await immersionRCLapRFCommandHandler.FailLaneGainConfiguration(timerId, lane, gain, "Connection is not established");
            return;
        }

        await connection.SetLaneGain(lane, gain);
        IEnumerable<LapRFLaneConfiguration> timerConfigurations = await connection.GetLaneConfigurations(lane);
        LapRFLaneConfiguration? laneConfiguration = timerConfigurations.FirstOrDefault();
        if (laneConfiguration == null)
        {
            await immersionRCLapRFCommandHandler.FailLaneGainConfiguration(timerId, lane, gain, "Lane configuration not found after setting gain");
            return;
        }
        await immersionRCLapRFCommandHandler.ConfirmLaneGainConfigured(timerId, lane, laneConfiguration.Gain);
    }
}
