using Microsoft.Extensions.Hosting;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.Node.Esp32.Abstractions;

namespace NaeTime.Hardware.Node.Esp32;

internal class NaeTimeNodeLaneFrequencyBackgroundService(IEventChannel eventChannel, INodeConnectionProvider connectionProvider, INaeTimeNodeCommandHandler commandHandler) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (NaeTimeNodeLaneFrequencyChangeRequested request in eventChannel.SubscribeAsync<NaeTimeNodeLaneFrequencyChangeRequested>(stoppingToken))
        {
            await HandleTuneRequest(request.TimerId, request.Lane, request.BandId, request.FrequencyInMHz);
        }
    }

    private async Task HandleTuneRequest(Guid timerId, byte lane, byte? bandId, int frequencyInMhz)
    {
        INodeConnection? connection = connectionProvider.GetNodeConnection(timerId);
        if (connection == null)
        {
            await commandHandler.FailLaneFrequencyTuning(timerId, lane, bandId, frequencyInMhz, "No connection found for the specified TimerId");
            return;
        }

        if (!connection.IsConnected)
        {
            await commandHandler.FailLaneFrequencyTuning(timerId, lane, bandId, frequencyInMhz, "Connection is not established");
            return;
        }

        if (await connection.SetLaneRadioFrequency(lane, bandId, frequencyInMhz).ConfigureAwait(false))
        {
            await commandHandler.ConfirmLaneFrequencyTuned(timerId, lane, bandId, frequencyInMhz);
        }
        else
        {
            await commandHandler.FailLaneFrequencyTuning(timerId, lane, bandId, frequencyInMhz, "Node rejected the lane frequency change");
        }
    }
}
