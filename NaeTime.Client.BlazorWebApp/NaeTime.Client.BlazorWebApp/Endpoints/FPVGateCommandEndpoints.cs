using Microsoft.AspNetCore.Mvc;
using NaeTime.Command.Abstractions;
using NaeTime.Hardware.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Endpoints;

public static class FPVGateCommandEndpoints
{
    /// <summary>Runs a command, returning why it was refused (such as a host that isn't valid) as a bad request.</summary>
    private static async Task<IResult> Run(Func<Task> command)
    {
        try
        {
            await command().ConfigureAwait(false);
            return Results.NoContent();
        }
        catch (ArgumentException ex)
        {
            string message = ex.ParamName is null ? ex.Message : ex.Message.Replace($" (Parameter '{ex.ParamName}')", string.Empty);
            return Results.BadRequest(message);
        }
    }

    public static void MapFPVGateCommandHandlerEndpoints(this WebApplication app)
    {
        // POST /api/fpvgate/register?id={id}&name={name}&host={host}&port={port}&lanes={lanes}
        app.MapPost("/api/fpvgate/register", (IFPVGateCommandHandler handler, [FromQuery] Guid id, [FromQuery] string name, [FromQuery] string host, [FromQuery] ushort port, [FromQuery] int lanes) =>
        {
            if (lanes < 1 || lanes > byte.MaxValue)
            {
                return Task.FromResult(Results.BadRequest($"Lanes must be between 1 and {byte.MaxValue}"));
            }
            return Run(() => handler.RegisterNetworkGate(id, name, host, port, (byte)lanes));
        });

        app.MapPost("/api/fpvgate/reconfigure", (IFPVGateCommandHandler handler, [FromQuery] Guid id, [FromQuery] string host, [FromQuery] ushort port)
            => Run(() => handler.ReconfigureNetworkDevice(id, host, port)));

        app.MapPost("/api/fpvgate/rename", (IFPVGateCommandHandler handler, [FromQuery] Guid id, [FromQuery] string name)
            => Run(() => handler.RenameDevice(id, name)));

        // The settings are the body
        app.MapPost("/api/fpvgate/request-lane-settings", (IFPVGateCommandHandler handler, [FromQuery] Guid id, [FromQuery] byte lane, [FromBody] GateLaneSettings settings)
            => Run(() => handler.RequestLaneSettings(id, lane, settings)));

        app.MapPost("/api/fpvgate/confirm-lane-settings", (IFPVGateCommandHandler handler, [FromQuery] Guid id, [FromQuery] byte lane, [FromBody] GateLaneSettings settings)
            => Run(() => handler.ConfirmLaneSettings(id, lane, settings)));

        app.MapPost("/api/fpvgate/fail-lane-settings", (IFPVGateCommandHandler handler, [FromQuery] Guid id, [FromQuery] byte lane, [FromQuery] string reason, [FromBody] GateLaneSettings settings)
            => Run(() => handler.FailLaneSettings(id, lane, settings, reason)));

        app.MapPost("/api/fpvgate/setup-lane", (IFPVGateCommandHandler handler, [FromQuery] Guid id, [FromQuery] byte lane, [FromQuery] bool isEnabled, [FromQuery] int frequencyInMHz, [FromQuery] byte? bandId)
            => Run(() => handler.SetupLaneForSession(id, lane, isEnabled, bandId, frequencyInMHz)));

        app.MapPost("/api/fpvgate/request-lane-status", (IFPVGateCommandHandler handler, [FromQuery] Guid id, [FromQuery] byte lane, [FromQuery] bool isEnabled)
            => Run(() => handler.RequestLaneStatus(id, lane, isEnabled)));

        app.MapPost("/api/fpvgate/request-frequency", (IFPVGateCommandHandler handler, [FromQuery] Guid id, [FromQuery] byte lane, [FromQuery] int frequencyInMHz, [FromQuery] byte? bandId)
            => Run(() => handler.RequestLaneFrequency(id, lane, bandId, frequencyInMHz)));

        app.MapPost("/api/fpvgate/request-entry-threshold", (IFPVGateCommandHandler handler, [FromQuery] Guid id, [FromQuery] byte lane, [FromQuery] byte threshold)
            => Run(() => handler.RequestLaneEntryThreshold(id, lane, threshold)));

        app.MapPost("/api/fpvgate/request-exit-threshold", (IFPVGateCommandHandler handler, [FromQuery] Guid id, [FromQuery] byte lane, [FromQuery] byte threshold)
            => Run(() => handler.RequestLaneExitThreshold(id, lane, threshold)));

        app.MapPost("/api/fpvgate/confirm-lane-count", (IFPVGateCommandHandler handler, [FromQuery] Guid id, [FromQuery] byte lanes)
            => Run(() => handler.ConfirmLaneCount(id, lanes)));

        app.MapPost("/api/fpvgate/mark-connected", (IFPVGateCommandHandler handler, [FromQuery] Guid id)
            => Run(() => handler.MarkAsConnected(id)));

        app.MapPost("/api/fpvgate/mark-disconnected", (IFPVGateCommandHandler handler, [FromQuery] Guid id)
            => Run(() => handler.MarkAsDisconnected(id)));

        app.MapPost("/api/fpvgate/mark-configuration-unconfirmed", (IFPVGateCommandHandler handler, [FromQuery] Guid id)
            => Run(() => handler.MarkConfigurationUnconfirmed(id)));

        // Asks a gate that hasn't been added yet for its info, to check it can be reached and read how many nodes it has
        app.MapGet("/api/fpvgate/probe-network", async (IFPVGateProbe probe, [FromQuery] string host, [FromQuery] ushort port, CancellationToken token) =>
        {
            FPVGateProbeResult result = await probe.ProbeNetworkGate(host, port, token).ConfigureAwait(false);
            return Results.Ok(result);
        });
    }
}
