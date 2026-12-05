using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.ImmersionRC.Abstractions;
using NaeTime.Hardware.ImmersionRC.Models;

namespace NaeTime.Hardware.ImmersionRC;

internal class ImmersionRCLapRFLaneStatusBackgroundService(ILogger<ImmersionRCLapRFLaneStatusBackgroundService> logger, IEventChannel eventChannel, ILapRFConnectionProvider lapRFConnectionProvider, IImmersionRCLapRFCommandHandler immersionRCLapRFCommandHandler) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (ImmersionRCLapRFLaneStatusChangeRequested request in eventChannel.SubscribeAsync<ImmersionRCLapRFLaneStatusChangeRequested>(stoppingToken))
        {
            try
            {
                await HandleStatusRequest(request.TimerId, request.Lane, request.IsEnabled);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Failed to handle {Request}", request);
            }
        }
    }

    private async Task HandleStatusRequest(Guid timerId, byte lane, bool isEnabled)
    {
        ILapRFConnection? connection = lapRFConnectionProvider.GetLapRFConnection(timerId);
        if (connection == null)
        {
            await immersionRCLapRFCommandHandler.FailLaneStatusConfiguration(timerId, lane, isEnabled, "No connection found for the specified TimerId");
            return;
        }

        if (!connection.IsConnected)
        {
            await immersionRCLapRFCommandHandler.FailLaneStatusConfiguration(timerId, lane, isEnabled, "Connection is not established");
            return;
        }

        await connection.SetLaneStatus(lane, isEnabled);
        IEnumerable<LapRFLaneConfiguration> timerConfigurations = await connection.GetLaneConfigurations(lane);
        LapRFLaneConfiguration? laneConfiguration = timerConfigurations.FirstOrDefault();
        if (laneConfiguration == null)
        {
            await immersionRCLapRFCommandHandler.FailLaneStatusConfiguration(timerId, lane, isEnabled, "Lane configuration not found after setting status");
            return;
        }
        await immersionRCLapRFCommandHandler.ConfirmLaneStatus(timerId, lane, laneConfiguration.IsEnabled);
    }
}
