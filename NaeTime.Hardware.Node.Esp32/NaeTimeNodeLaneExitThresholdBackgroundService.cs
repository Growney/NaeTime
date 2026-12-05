using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.Node.Esp32.Abstractions;

namespace NaeTime.Hardware.Node.Esp32;

internal class NaeTimeNodeLaneExitThresholdBackgroundService(ILogger<NaeTimeNodeLaneExitThresholdBackgroundService> logger, IEventChannel eventChannel, INodeConnectionProvider connectionProvider, INaeTimeNodeCommandHandler commandHandler) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (NaeTimeNodeLaneExitThresholdChangeRequested request in eventChannel.SubscribeAsync<NaeTimeNodeLaneExitThresholdChangeRequested>(stoppingToken))
        {
            try
            {
                await HandleExitThresholdRequest(request.TimerId, request.Lane, request.Threshold);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Failed to handle {Request}", request);
            }
        }
    }

    private async Task HandleExitThresholdRequest(Guid timerId, byte lane, ushort threshold)
    {
        INodeConnection? connection = connectionProvider.GetNodeConnection(timerId);
        if (connection == null)
        {
            await commandHandler.FailLaneExitThresholdConfiguration(timerId, lane, threshold, "No connection found for the specified TimerId");
            return;
        }

        if (!connection.IsConnected)
        {
            await commandHandler.FailLaneExitThresholdConfiguration(timerId, lane, threshold, "Connection is not established");
            return;
        }

        if (await connection.SetLaneExitThreshold(lane, threshold).ConfigureAwait(false))
        {
            await commandHandler.ConfirmLaneExitThreshold(timerId, lane, threshold).ConfigureAwait(false);
        }
        else
        {
            await commandHandler.FailLaneExitThresholdConfiguration(timerId, lane, threshold, "Node rejected the lane exit threshold change");
        }
    }
}
