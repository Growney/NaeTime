using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.ImmersionRC.Abstractions;
using NaeTime.Hardware.ImmersionRC.Models;

namespace NaeTime.Hardware.ImmersionRC;

/// <summary>
/// Sends everything asked of a lane to the LapRF, reads the lane back and confirms what it has for those settings in one command.
/// </summary>
internal class ImmersionRCLapRFLaneSettingsBackgroundService(ILogger<ImmersionRCLapRFLaneSettingsBackgroundService> logger, IEventChannel eventChannel, ILapRFConnectionProvider lapRFConnectionProvider, IImmersionRCLapRFCommandHandler immersionRCLapRFCommandHandler) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (ImmersionRCLapRFLaneSettingsChangeRequested request in eventChannel.SubscribeAsync<ImmersionRCLapRFLaneSettingsChangeRequested>(stoppingToken))
        {
            try
            {
                await HandleRequest(request);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Failed to handle {Request}", request);
            }
        }
    }

    private async Task HandleRequest(ImmersionRCLapRFLaneSettingsChangeRequested request)
    {
        Guid timerId = request.TimerId;
        byte lane = request.Lane;
        LapRFLaneSettings requested = new(request.IsEnabled,
            request.Frequency is TimerLaneFrequencyChange frequency ? new LaneFrequency(frequency.BandId, frequency.FrequencyInMHz) : null,
            request.Gain,
            request.Threshold);

        ILapRFConnection? connection = lapRFConnectionProvider.GetLapRFConnection(timerId);
        if (connection == null)
        {
            await immersionRCLapRFCommandHandler.FailLaneSettings(timerId, lane, requested, "No connection found for the specified TimerId");
            return;
        }

        if (!connection.IsConnected)
        {
            await immersionRCLapRFCommandHandler.FailLaneSettings(timerId, lane, requested, "Connection is not established");
            return;
        }

        if (requested.IsEnabled is bool isEnabled)
        {
            await connection.SetLaneStatus(lane, isEnabled);
        }
        if (requested.Frequency is LaneFrequency laneFrequency)
        {
            await connection.SetLaneRadioFrequency(lane, laneFrequency.BandId, laneFrequency.FrequencyInMHz);
        }
        if (requested.Gain is ushort gain)
        {
            await connection.SetLaneGain(lane, gain);
        }
        if (requested.Threshold is float threshold)
        {
            await connection.SetLaneThreshold(lane, threshold);
        }

        IEnumerable<LapRFLaneConfiguration> timerConfigurations = await connection.GetLaneConfigurations(lane);
        LapRFLaneConfiguration? laneConfiguration = timerConfigurations.FirstOrDefault();
        if (laneConfiguration == null)
        {
            await immersionRCLapRFCommandHandler.FailLaneSettings(timerId, lane, requested, "Lane configuration not found after setting it");
            return;
        }

        // What the LapRF has for the settings it was sent
        await immersionRCLapRFCommandHandler.ConfirmLaneSettings(timerId, lane, new LapRFLaneSettings(
            requested.IsEnabled is null ? null : laneConfiguration.IsEnabled,
            requested.Frequency is null ? null : new LaneFrequency(laneConfiguration.BandId, laneConfiguration.FrequencyInMhz),
            requested.Gain is null ? null : laneConfiguration.Gain,
            requested.Threshold is null ? null : laneConfiguration.Threshold));
    }
}
