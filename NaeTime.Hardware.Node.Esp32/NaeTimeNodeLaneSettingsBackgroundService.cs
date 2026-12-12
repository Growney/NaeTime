using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.Node.Esp32.Abstractions;

namespace NaeTime.Hardware.Node.Esp32;

/// <summary>
/// Sends everything asked of a lane to the node, then confirms what the node took in one command and fails anything it didn't in another.
/// </summary>
internal class NaeTimeNodeLaneSettingsBackgroundService(ILogger<NaeTimeNodeLaneSettingsBackgroundService> logger, IEventChannel eventChannel, INodeConnectionProvider connectionProvider, INaeTimeNodeCommandHandler commandHandler) : BackgroundService
{
    private static readonly NodeLaneSettings _none = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (NaeTimeNodeLaneSettingsChangeRequested request in eventChannel.SubscribeAsync<NaeTimeNodeLaneSettingsChangeRequested>(stoppingToken))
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

    private static NodeLaneSettings ToCommand(NaeTimeNodeLaneSettingsChangeRequested request)
        => new(request.IsEnabled,
            request.Frequency is TimerLaneFrequencyChange frequency ? new LaneFrequency(frequency.BandId, frequency.FrequencyInMHz) : null,
            request.EntryThreshold,
            request.ExitThreshold,
            request.PassColour,
            request.Detection is NaeTimeNodeLaneDetectionChange d ? new NodeDetectionSettings(d.IsAutomatic, d.EntryPercent, d.ExitPercent, d.AcceptPercent, d.TimingPercent, d.MinimumPeakHeight, d.PoweredMargin, d.FlyingMovement, d.MergeMilliseconds) : null);

    private async Task HandleRequest(NaeTimeNodeLaneSettingsChangeRequested request)
    {
        Guid timerId = request.TimerId;
        byte lane = request.Lane;
        NodeLaneSettings requested = ToCommand(request);

        INodeConnection? connection = connectionProvider.GetNodeConnection(timerId);
        if (connection == null)
        {
            await commandHandler.FailLaneSettings(timerId, lane, requested, "No connection found for the specified TimerId");
            return;
        }

        if (!connection.IsConnected)
        {
            await commandHandler.FailLaneSettings(timerId, lane, requested, "Connection is not established");
            return;
        }

        NodeLaneSettings accepted = _none;
        NodeLaneSettings rejected = _none;
        List<string> rejections = [];

        async Task Send(bool isRequested, Func<ValueTask<bool>> send, Func<NodeLaneSettings, NodeLaneSettings> with, string name)
        {
            if (!isRequested)
            {
                return;
            }
            if (await send().ConfigureAwait(false))
            {
                accepted = with(accepted);
            }
            else
            {
                rejected = with(rejected);
                rejections.Add(name);
            }
        }

        await Send(requested.IsEnabled is not null,
            () => connection.SetLaneEnabled(lane, requested.IsEnabled!.Value),
            x => x with { IsEnabled = requested.IsEnabled }, "status");

        await Send(requested.Frequency is not null,
            () => connection.SetLaneRadioFrequency(lane, requested.Frequency!.BandId, requested.Frequency.FrequencyInMHz),
            x => x with { Frequency = requested.Frequency }, "frequency");

        await Send(requested.EntryThreshold is not null,
            () => connection.SetLaneEntryThreshold(lane, requested.EntryThreshold!.Value),
            x => x with { EntryThreshold = requested.EntryThreshold }, "entry threshold");

        await Send(requested.ExitThreshold is not null,
            () => connection.SetLaneExitThreshold(lane, requested.ExitThreshold!.Value),
            x => x with { ExitThreshold = requested.ExitThreshold }, "exit threshold");

        await Send(requested.Detection is not null,
            () => connection.SetLaneDetection(lane, requested.Detection!),
            x => x with { Detection = requested.Detection }, "detection settings (firmware may predate automatic detection)");

        await Send(requested.PassColour is not null,
            () =>
            {
                uint colour = requested.PassColour!.Value;
                (byte red, byte green, byte blue) = PassColour.ToRgb(colour);
                return connection.SetLanePassColour(lane, red, green, blue, colour == 0 ? (ushort)0 : PassColour.FlashDurationMs);
            },
            x => x with { PassColour = requested.PassColour }, "pass colour");

        if (accepted != _none)
        {
            await commandHandler.ConfirmLaneSettings(timerId, lane, accepted);
        }
        if (rejected != _none)
        {
            await commandHandler.FailLaneSettings(timerId, lane, rejected, $"Node rejected the lane's {string.Join(", ", rejections)}");
        }
    }
}
