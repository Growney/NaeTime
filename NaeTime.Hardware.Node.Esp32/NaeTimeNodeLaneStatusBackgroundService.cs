using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.Node.Esp32.Abstractions;

namespace NaeTime.Hardware.Node.Esp32;

internal class NaeTimeNodeLaneStatusBackgroundService(ILogger<NaeTimeNodeLaneStatusBackgroundService> logger, IEventChannel eventChannel, INodeConnectionProvider connectionProvider, INaeTimeNodeCommandHandler commandHandler) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (NaeTimeNodeLaneStatusChangeRequested request in eventChannel.SubscribeAsync<NaeTimeNodeLaneStatusChangeRequested>(stoppingToken))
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
        INodeConnection? connection = connectionProvider.GetNodeConnection(timerId);
        if (connection == null)
        {
            await commandHandler.FailLaneStatusConfiguration(timerId, lane, isEnabled, "No connection found for the specified TimerId");
            return;
        }

        if (!connection.IsConnected)
        {
            await commandHandler.FailLaneStatusConfiguration(timerId, lane, isEnabled, "Connection is not established");
            return;
        }

        if (await connection.SetLaneEnabled(lane, isEnabled).ConfigureAwait(false))
        {
            await commandHandler.ConfirmLaneStatus(timerId, lane, isEnabled).ConfigureAwait(false);
        }
        else
        {
            await commandHandler.FailLaneStatusConfiguration(timerId, lane, isEnabled, "Node rejected the lane status change");
        }
    }
}
