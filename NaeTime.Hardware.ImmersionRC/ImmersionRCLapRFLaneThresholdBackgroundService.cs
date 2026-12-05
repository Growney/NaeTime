using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.ImmersionRC.Abstractions;
using NaeTime.Hardware.ImmersionRC.Models;

namespace NaeTime.Hardware.ImmersionRC;

internal class ImmersionRCLapRFLaneThresholdBackgroundService(ILogger<ImmersionRCLapRFLaneThresholdBackgroundService> logger, IEventChannel eventChannel, ILapRFConnectionProvider lapRFConnectionProvider, IImmersionRCLapRFCommandHandler immersionRCLapRFCommandHandler) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (ImmersionRCLapRFLaneThresholdChangeRequested request in eventChannel.SubscribeAsync<ImmersionRCLapRFLaneThresholdChangeRequested>(stoppingToken))
        {
            try
            {
                await HandleThresholdRequest(request.TimerId, request.Lane, request.Threshold);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Failed to handle {Request}", request);
            }
        }
    }

    private async Task HandleThresholdRequest(Guid timerId, byte lane, float threshold)
    {
        ILapRFConnection? connection = lapRFConnectionProvider.GetLapRFConnection(timerId);
        if (connection == null)
        {
            await immersionRCLapRFCommandHandler.FailLaneThresholdConfiguration(timerId, lane, threshold, "No connection found for the specified TimerId");
            return;
        }

        if (!connection.IsConnected)
        {
            await immersionRCLapRFCommandHandler.FailLaneThresholdConfiguration(timerId, lane, threshold, "Connection is not established");
            return;
        }

        await connection.SetLaneThreshold(lane, threshold);
        IEnumerable<LapRFLaneConfiguration> timerConfigurations = await connection.GetLaneConfigurations(lane);
        LapRFLaneConfiguration? laneConfiguration = timerConfigurations.FirstOrDefault();
        if (laneConfiguration == null)
        {
            await immersionRCLapRFCommandHandler.FailLaneThresholdConfiguration(timerId, lane, threshold, "Lane configuration not found after setting threshold");
            return;
        }
        await immersionRCLapRFCommandHandler.ConfirmLaneThresholdConfigured(timerId, lane, laneConfiguration.Threshold);
    }
}
