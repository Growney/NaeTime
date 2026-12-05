using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.Node.Esp32.Abstractions;

namespace NaeTime.Hardware.Node.Esp32;

internal class NaeTimeNodeLanePassColourBackgroundService(ILogger<NaeTimeNodeLanePassColourBackgroundService> logger, IEventChannel eventChannel, INodeConnectionProvider connectionProvider, INaeTimeNodeCommandHandler commandHandler) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (NaeTimeNodeLanePassColourChangeRequested request in eventChannel.SubscribeAsync<NaeTimeNodeLanePassColourChangeRequested>(stoppingToken))
        {
            try
            {
                await HandlePassColourRequest(request.TimerId, request.Lane, request.Colour);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Failed to handle {Request}", request);
            }
        }
    }

    private async Task HandlePassColourRequest(Guid timerId, byte lane, uint colour)
    {
        INodeConnection? connection = connectionProvider.GetNodeConnection(timerId);
        if (connection == null)
        {
            await commandHandler.FailLanePassColourConfiguration(timerId, lane, colour, "No connection found for the specified TimerId");
            return;
        }

        if (!connection.IsConnected)
        {
            await commandHandler.FailLanePassColourConfiguration(timerId, lane, colour, "Connection is not established");
            return;
        }

        (byte red, byte green, byte blue) = PassColour.ToRgb(colour);
        ushort flashDurationMs = colour == 0 ? (ushort)0 : PassColour.FlashDurationMs;

        if (await connection.SetLanePassColour(lane, red, green, blue, flashDurationMs).ConfigureAwait(false))
        {
            await commandHandler.ConfirmLanePassColour(timerId, lane, colour);
        }
        else
        {
            await commandHandler.FailLanePassColourConfiguration(timerId, lane, colour, "Node rejected the lane pass colour change");
        }
    }
}
