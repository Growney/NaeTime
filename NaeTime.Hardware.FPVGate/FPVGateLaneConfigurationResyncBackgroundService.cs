using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.FPVGate.Abstractions;
using NaeTime.Hardware.FPVGate.Models;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Hardware.FPVGate;

/// <summary>
/// Reads what the gate has when it (re)connects: how many nodes it has, and each node's settings, which are confirmed as its lane's.
/// Anything that isn't what the lane is asked to have is then a mismatch, and is sent to the gate again.
/// </summary>
internal class FPVGateLaneConfigurationResyncBackgroundService(ILogger<FPVGateLaneConfigurationResyncBackgroundService> logger, IEventChannel eventChannel, IFPVGateConnectionProvider connectionProvider,
    IFPVGateCommandHandler commandHandler, IHardwareQueryHandler hardwareQueryHandler) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (FPVGateLaneConfigurationResyncRequested resync in eventChannel.SubscribeAsync<FPVGateLaneConfigurationResyncRequested>(stoppingToken))
        {
            try
            {
                await HandleResync(resync.TimerId);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Failed to handle {Request}", resync);
            }
        }
    }

    internal async Task HandleResync(Guid timerId)
    {
        IFPVGateConnection? connection = connectionProvider.GetConnection(timerId);
        if (connection == null || !connection.IsConnected)
        {
            return;
        }

        FPVGateInfo? info = await connection.ReadInfoAsync();
        if (info == null || info.Nodes.Count is 0 or > byte.MaxValue)
        {
            return;
        }

        // The node count can change between connections (the gate's firmware changed between builds), so it's checked first: the lanes
        // confirmed below must exist
        await commandHandler.ConfirmLaneCount(timerId, (byte)info.Nodes.Count);

        for (byte lane = 0; lane < info.Nodes.Count; lane++)
        {
            FPVGateNode node = info.Nodes[lane];
            FPVGateLane? desired = await hardwareQueryHandler.GetFPVGateLane(timerId, lane);

            GateLaneSettings settings;
            if (node.FrequencyInMHz == 0 && info.CanTurnNodesOff)
            {
                // The node is off, so the lane isn't enabled. If it's meant to be off, its frequency is the one kept for when it's enabled.
                connection.SetLaneEnabled(lane, false);
                LaneFrequency? kept = desired is { IsEnabled.Requested: false, FrequencyInMHz.Requested: int frequency }
                    ? new LaneFrequency(desired.BandId.Requested, frequency)
                    : null;
                settings = new GateLaneSettings(false, kept, node.EntryThreshold, node.ExitThreshold);
            }
            else
            {
                // The gate doesn't know about bands, so the frequency's band is the one asked for if it's the frequency asked for
                byte? bandId = desired?.FrequencyInMHz.Requested == node.FrequencyInMHz ? desired.BandId.Requested : null;
                settings = new GateLaneSettings(connection.IsLaneEnabled(lane), new LaneFrequency(bandId, node.FrequencyInMHz), node.EntryThreshold, node.ExitThreshold);
            }

            await commandHandler.ConfirmLaneSettings(timerId, lane, settings);
        }
    }
}
