using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.ImmersionRC.Abstractions;
using NaeTime.Hardware.ImmersionRC.Models;

namespace NaeTime.Hardware.ImmersionRC;

internal class ImmersionRCLapRFLaneFrequencyBackgroundService(ILogger<ImmersionRCLapRFLaneFrequencyBackgroundService> logger, IEventChannel eventChannel, ILapRFConnectionProvider lapRFConnectionProvider, IImmersionRCLapRFCommandHandler immersionRCLapRFCommandHandler) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (ImmersionRCLapRFLaneFrequencyChangeRequested request in eventChannel.SubscribeAsync<ImmersionRCLapRFLaneFrequencyChangeRequested>(stoppingToken))
        {
            try
            {
                await HandleTuneRequest(request.TimerId, request.Lane, request.BandId, request.FrequencyInMHz);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Failed to handle {Request}", request);
            }
        }
    }

    private async Task HandleTuneRequest(Guid timerId, byte lane, byte? bandId, int frequencyInMhz)
    {
        ILapRFConnection? connection = lapRFConnectionProvider.GetLapRFConnection(timerId);
        if (connection == null)
        {
            await immersionRCLapRFCommandHandler.FailLaneFrequencyTuning(timerId, lane, bandId, frequencyInMhz, "No connection found for the specified TimerId");
            return;
        }

        if (!connection.IsConnected)
        {
            await immersionRCLapRFCommandHandler.FailLaneFrequencyTuning(timerId, lane, bandId, frequencyInMhz, "Connection is not established");
            return;
        }

        await connection.SetLaneRadioFrequency(lane, bandId, frequencyInMhz);
        IEnumerable<LapRFLaneConfiguration> timerConfigurations = await connection.GetLaneConfigurations(lane);
        LapRFLaneConfiguration? laneConfiguration = timerConfigurations.FirstOrDefault();
        if (laneConfiguration == null)
        {
            await immersionRCLapRFCommandHandler.FailLaneFrequencyTuning(timerId, lane, bandId, frequencyInMhz, "Lane configuration not found after setting frequency");
            return;
        }
        await immersionRCLapRFCommandHandler.ConfirmLaneFrequencyTuned(timerId, lane, laneConfiguration.BandId, laneConfiguration.FrequencyInMhz);
    }
}
