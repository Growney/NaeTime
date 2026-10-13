using Microsoft.Extensions.Hosting;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.Node.Esp32.Abstractions;

namespace NaeTime.Hardware.Node.Esp32;

internal class NaeTimeNodeLaneEntryThresholdBackgroundService(IEventChannel eventChannel, INodeConnectionProvider connectionProvider, INaeTimeNodeCommandHandler commandHandler) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (NaeTimeNodeLaneEntryThresholdChangeRequested request in eventChannel.SubscribeAsync<NaeTimeNodeLaneEntryThresholdChangeRequested>(stoppingToken))
        {
            await HandleEntryThresholdRequest(request.TimerId, request.Lane, request.Threshold);
        }
    }

    private async Task HandleEntryThresholdRequest(Guid timerId, byte lane, ushort threshold)
    {
        INodeConnection? connection = connectionProvider.GetNodeConnection(timerId);
        if (connection == null)
        {
            await commandHandler.FailLaneEntryThresholdConfiguration(timerId, lane, threshold, "No connection found for the specified TimerId");
            return;
        }

        if (!connection.IsConnected)
        {
            await commandHandler.FailLaneEntryThresholdConfiguration(timerId, lane, threshold, "Connection is not established");
            return;
        }

        if (await connection.SetLaneEntryThreshold(lane, threshold).ConfigureAwait(false))
        {
            await commandHandler.ConfirmLaneEntryThreshold(timerId, lane, threshold).ConfigureAwait(false);
        }
        else
        {
            await commandHandler.FailLaneEntryThresholdConfiguration(timerId, lane, threshold, "Node rejected the lane entry threshold change");
        }
    }
}
