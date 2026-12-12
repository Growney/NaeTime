using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.Node.Esp32.Abstractions;

namespace NaeTime.Hardware.Node.Esp32;

/// <summary>Asks the node to start learning about a lane again.</summary>
internal class NaeTimeNodeLaneDetectionResetBackgroundService(ILogger<NaeTimeNodeLaneDetectionResetBackgroundService> logger, IEventChannel eventChannel, INodeConnectionProvider connectionProvider) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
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
}
