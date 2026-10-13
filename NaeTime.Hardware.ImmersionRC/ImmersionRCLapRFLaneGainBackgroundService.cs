using Microsoft.Extensions.Hosting;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.ImmersionRC.Abstractions;
using NaeTime.Hardware.ImmersionRC.Models;

namespace NaeTime.Hardware.ImmersionRC;

internal class ImmersionRCLapRFLaneGainBackgroundService(IEventChannel eventChannel, ILapRFConnectionProvider lapRFConnectionProvider, IImmersionRCLapRFCommandHandler immersionRCLapRFCommandHandler) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (ImmersionRCLapRFLaneGainChangeRequested request in eventChannel.SubscribeAsync<ImmersionRCLapRFLaneGainChangeRequested>(stoppingToken))
        {
            await HandleGainRequest(request.TimerId, request.Lane, request.Gain);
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
