using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.Node.Esp32.Abstractions;

namespace NaeTime.Hardware.Node.Esp32;

/// <summary>Sends lane pass detection settings, and requests to start learning again, to the node.</summary>
internal class NaeTimeNodeLaneDetectionBackgroundService(ILogger<NaeTimeNodeLaneDetectionBackgroundService> logger, IEventChannel eventChannel, INodeConnectionProvider connectionProvider, INaeTimeNodeCommandHandler commandHandler) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => Task.WhenAll(HandleSettingsAsync(stoppingToken), HandleResetsAsync(stoppingToken));

    private async Task HandleSettingsAsync(CancellationToken stoppingToken)
    {
        await foreach (NaeTimeNodeLaneDetectionChangeRequested request in eventChannel.SubscribeAsync<NaeTimeNodeLaneDetectionChangeRequested>(stoppingToken))
        {
            try
            {
                NodeDetectionSettings settings = new(request.IsAutomatic, request.EntryPercent, request.ExitPercent, request.AcceptPercent, request.TimingPercent, request.MinimumPeakHeight, request.PoweredMargin, request.FlyingMovement, request.MergeMilliseconds);
                await HandleSettingsRequest(request.TimerId, request.Lane, settings);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Failed to handle {Request}", request);
            }
        }
    }

    private async Task HandleResetsAsync(CancellationToken stoppingToken)
    {
        await foreach (NaeTimeNodeLaneDetectionResetRequested request in eventChannel.SubscribeAsync<NaeTimeNodeLaneDetectionResetRequested>(stoppingToken))
        {
            try
            {
                INodeConnection? connection = connectionProvider.GetNodeConnection(request.TimerId);
                if (connection == null || !connection.IsConnected || !await connection.ResetLaneDetection(request.Lane).ConfigureAwait(false))
                {
                    logger.LogWarning("Node {TimerId} didn't reset detection on lane {Lane}", request.TimerId, request.Lane);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Failed to handle {Request}", request);
            }
        }
    }

    private async Task HandleSettingsRequest(Guid timerId, byte lane, NodeDetectionSettings settings)
    {
        INodeConnection? connection = connectionProvider.GetNodeConnection(timerId);
        if (connection == null)
        {
            await commandHandler.FailLaneDetectionConfiguration(timerId, lane, settings, "No connection found for the specified TimerId");
            return;
        }

        if (!connection.IsConnected)
        {
            await commandHandler.FailLaneDetectionConfiguration(timerId, lane, settings, "Connection is not established");
            return;
        }

        if (await connection.SetLaneDetection(lane, settings).ConfigureAwait(false))
        {
            await commandHandler.ConfirmLaneDetection(timerId, lane, settings).ConfigureAwait(false);
        }
        else
        {
            await commandHandler.FailLaneDetectionConfiguration(timerId, lane, settings, "Node rejected the detection settings (firmware may predate automatic detection)");
        }
    }
}
