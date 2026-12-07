using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.Node.Esp32.Abstractions;

namespace NaeTime.Hardware.Node.Esp32;

internal class NaeTimeNodeAdcAttenuationBackgroundService(ILogger<NaeTimeNodeAdcAttenuationBackgroundService> logger, IEventChannel eventChannel, INodeConnectionProvider connectionProvider, INaeTimeNodeCommandHandler commandHandler) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (NaeTimeNodeAdcAttenuationChangeRequested request in eventChannel.SubscribeAsync<NaeTimeNodeAdcAttenuationChangeRequested>(stoppingToken))
        {
            try
            {
                await HandleAdcAttenuationRequest(request.TimerId, request.Attenuation);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Failed to handle {Request}", request);
            }
        }
    }

    private async Task HandleAdcAttenuationRequest(Guid timerId, byte attenuation)
    {
        INodeConnection? connection = connectionProvider.GetNodeConnection(timerId);
        if (connection == null)
        {
            await commandHandler.FailAdcAttenuationConfiguration(timerId, attenuation, "No connection found for the specified TimerId");
            return;
        }

        if (!connection.IsConnected)
        {
            await commandHandler.FailAdcAttenuationConfiguration(timerId, attenuation, "Connection is not established");
            return;
        }

        if (await connection.SetAdcAttenuation(attenuation).ConfigureAwait(false))
        {
            await commandHandler.ConfirmAdcAttenuation(timerId, attenuation);
        }
        else
        {
            await commandHandler.FailAdcAttenuationConfiguration(timerId, attenuation, "Node rejected the ADC attenuation change");
        }
    }
}
