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
/// Sends everything asked of a lane to the gate, then confirms what the gate stored as asked in one command and fails anything it
/// didn't in another.
/// <para>
/// The gate has no way of disabling a node other than turning a multi-pilot gate's node off by setting it to 0 MHz. So a lane that
/// isn't enabled has its passes and RSSI dropped by the connection, and on a multi-pilot gate its node is turned off too, which leaves
/// the gate's receiver more time for the lanes in use. A disabled lane's frequency is kept for when it's enabled again.
/// </para>
/// </summary>
internal class FPVGateLaneSettingsBackgroundService(ILogger<FPVGateLaneSettingsBackgroundService> logger, IEventChannel eventChannel, IFPVGateConnectionProvider connectionProvider,
    IFPVGateCommandHandler commandHandler, IHardwareQueryHandler hardwareQueryHandler) : BackgroundService
{
    private static readonly GateLaneSettings _none = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (FPVGateLaneSettingsChangeRequested request in eventChannel.SubscribeAsync<FPVGateLaneSettingsChangeRequested>(stoppingToken))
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

    private static GateLaneSettings ToCommand(FPVGateLaneSettingsChangeRequested request)
        => new(request.IsEnabled,
            request.Frequency is TimerLaneFrequencyChange frequency ? new LaneFrequency(frequency.BandId, frequency.FrequencyInMHz) : null,
            request.EntryThreshold,
            request.ExitThreshold);

    internal async Task HandleRequest(FPVGateLaneSettingsChangeRequested request)
    {
        Guid timerId = request.TimerId;
        byte lane = request.Lane;
        GateLaneSettings requested = ToCommand(request);

        IFPVGateConnection? connection = connectionProvider.GetConnection(timerId);
        if (connection == null)
        {
            await commandHandler.FailLaneSettings(timerId, lane, requested, "No connection found for the specified TimerId");
            return;
        }

        if (!connection.IsConnected || connection.Info is not FPVGateInfo info)
        {
            await commandHandler.FailLaneSettings(timerId, lane, requested, "Connection is not established");
            return;
        }

        if (lane >= info.Nodes.Count)
        {
            await commandHandler.FailLaneSettings(timerId, lane, requested, $"The gate has no node {lane + 1}; it has {info.Nodes.Count}");
            return;
        }

        GateLaneSettings accepted = _none;
        GateLaneSettings rejected = _none;
        List<string> rejections = [];

        void Accept(Func<GateLaneSettings, GateLaneSettings> with) => accepted = with(accepted);
        void Reject(Func<GateLaneSettings, GateLaneSettings> with, string reason)
        {
            rejected = with(rejected);
            rejections.Add(reason);
        }

        int? InRange(int? frequencyInMHz) => frequencyInMHz is int value && info.IsInRange(value) ? value : null;

        // A frequency the gate can't tune to isn't sent: the multi-pilot gate would turn the node off instead
        LaneFrequency? frequency = requested.Frequency;
        if (frequency is not null && !info.IsInRange(frequency.FrequencyInMHz))
        {
            LaneFrequency outOfRange = frequency;
            Reject(x => x with { Frequency = outOfRange }, $"frequency ({outOfRange.FrequencyInMHz} MHz is outside its {info.MinimumFrequencyInMHz}-{info.MaximumFrequencyInMHz} MHz)");
            frequency = null;
        }

        // Whether the lane is enabled decides the frequency the gate is sent, so both are worked out from everything the lane is asked to
        // have, not just what's changed
        FPVGateLane? desired = await hardwareQueryHandler.GetFPVGateLane(timerId, lane);
        bool isEnabled = requested.IsEnabled ?? desired?.IsEnabled.Requested ?? connection.IsLaneEnabled(lane);
        bool turnOff = !isEnabled && info.CanTurnNodesOff;
        int? tuneTo = frequency?.FrequencyInMHz ?? InRange(desired?.FrequencyInMHz.Requested) ?? InRange(info.Nodes[lane].FrequencyInMHz);

        int? gateFrequency = requested.IsEnabled is not null || frequency is not null
            ? turnOff ? 0 : tuneTo
            : null;

        if (requested.IsEnabled is bool enable)
        {
            connection.SetLaneEnabled(lane, enable);
        }

        FPVGateNode node = info.Nodes[lane];
        if (gateFrequency is not null || requested.EntryThreshold is not null || requested.ExitThreshold is not null)
        {
            FPVGateNode? stored = await connection.SetNodeAsync(lane, gateFrequency, requested.EntryThreshold, requested.ExitThreshold);
            if (stored is null)
            {
                await commandHandler.FailLaneSettings(timerId, lane, requested, "The gate didn't answer");
                return;
            }
            node = stored;
        }

        if (requested.IsEnabled is bool enabled)
        {
            // Enabling a multi-pilot gate's node that it still has off (there was no frequency it could tune to)
            if (enabled && info.CanTurnNodesOff && node.FrequencyInMHz == 0)
            {
                Reject(x => x with { IsEnabled = enabled }, "status (its node is still off)");
            }
            else
            {
                Accept(x => x with { IsEnabled = enabled });
            }
        }

        if (frequency is LaneFrequency asked)
        {
            if (turnOff || node.FrequencyInMHz == asked.FrequencyInMHz)
            {
                // A node that's off doesn't have a frequency; it's tuned to the one asked for when the lane is enabled
                Accept(x => x with { Frequency = asked });
            }
            else
            {
                Reject(x => x with { Frequency = asked }, $"frequency (it has {node.FrequencyInMHz} MHz)");
            }
        }

        if (requested.EntryThreshold is byte entry)
        {
            if (node.EntryThreshold == entry)
            {
                Accept(x => x with { EntryThreshold = entry });
            }
            else
            {
                Reject(x => x with { EntryThreshold = entry }, $"entry threshold (it has {node.EntryThreshold})");
            }
        }

        if (requested.ExitThreshold is byte exit)
        {
            if (node.ExitThreshold == exit)
            {
                Accept(x => x with { ExitThreshold = exit });
            }
            else
            {
                Reject(x => x with { ExitThreshold = exit }, $"exit threshold (it has {node.ExitThreshold})");
            }
        }

        if (accepted != _none)
        {
            await commandHandler.ConfirmLaneSettings(timerId, lane, accepted);
        }
        if (rejected != _none)
        {
            await commandHandler.FailLaneSettings(timerId, lane, rejected, $"The gate didn't take the lane's {string.Join(", ", rejections)}");
        }
    }
}
