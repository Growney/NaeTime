using Microsoft.AspNetCore.Mvc;
using NaeTime.Command.Abstractions;
using NaeTime.Hardware.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Endpoints;

public static class NaeTimeNodeCommandEndpoints
{
    // The query string NaeTimeNodeCommandClient sends detection settings as
    public record struct DetectionSettingsQuery(
        [FromQuery] bool IsAutomatic,
        [FromQuery] byte EntryPercent,
        [FromQuery] byte ExitPercent,
        [FromQuery] byte AcceptPercent,
        [FromQuery] byte TimingPercent,
        [FromQuery] ushort MinimumPeakHeight,
        [FromQuery] ushort PoweredMargin,
        [FromQuery] ushort FlyingMovement,
        [FromQuery] ushort MergeMilliseconds)
    {
        public readonly NodeDetectionSettings ToSettings() => new(IsAutomatic, EntryPercent, ExitPercent, AcceptPercent, TimingPercent, MinimumPeakHeight, PoweredMargin, FlyingMovement, MergeMilliseconds);
    }

    public static void MapNaeTimeNodeCommandHandlerEndpoints(this WebApplication app)
    {
        app.MapPost("/api/node/configure-serial-esp32", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] string name, [FromQuery] string port, [FromQuery] int lanes) =>
        {
            await handler.RegisterSerialEsp32Node(id, name, port, (byte)lanes).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/reconfigure-serial", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] string port) =>
        {
            await handler.ChangeSerialEsp32Configuration(id, port).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/rename", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] string name) =>
        {
            await handler.RenameDevice(id, name).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/request-enable-lane", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane) =>
        {
            await handler.RequestLaneStatus(id, (byte)lane, true).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/request-disable-lane", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane) =>
        {
            await handler.RequestLaneStatus(id, (byte)lane, false).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/confirm-enabled", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane) =>
        {
            await handler.ConfirmLaneStatus(id, (byte)lane, true).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/confirm-disabled", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane) =>
        {
            await handler.ConfirmLaneStatus(id, (byte)lane, false).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/request-frequency", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane, [FromQuery] int? bandId, [FromQuery] int frequencyInMHz) =>
        {
            byte? band = bandId.HasValue ? (byte?)bandId.Value : null;
            await handler.RequestLaneFrequency(id, (byte)lane, band, frequencyInMHz).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/confirm-frequency", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane, [FromQuery] int? bandId, [FromQuery] int frequencyInMHz) =>
        {
            byte? band = bandId.HasValue ? (byte?)bandId.Value : null;
            await handler.ConfirmLaneFrequencyTuned(id, (byte)lane, band, frequencyInMHz).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/request-entry-threshold", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane, [FromQuery] int threshold) =>
        {
            await handler.RequestLaneEntryThreshold(id, (byte)lane, (ushort)threshold).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/confirm-entry-threshold", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane, [FromQuery] int threshold) =>
        {
            await handler.ConfirmLaneEntryThreshold(id, (byte)lane, (ushort)threshold).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/request-exit-threshold", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane, [FromQuery] int threshold) =>
        {
            await handler.RequestLaneExitThreshold(id, (byte)lane, (ushort)threshold).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/confirm-exit-threshold", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane, [FromQuery] int threshold) =>
        {
            await handler.ConfirmLaneExitThreshold(id, (byte)lane, (ushort)threshold).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/register-network", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] string name, [FromQuery] string host, [FromQuery] ushort port, [FromQuery] int lanes) =>
        {
            // host can be an IP address or a domain name
            string? hostError = NetworkHost.GetValidationError(host);
            if (hostError != null)
            {
                return Results.BadRequest(hostError);
            }
            await handler.RegisterNetworkNode(id, name, host, port, (byte)lanes).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/reconfigure-network", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] string host, [FromQuery] ushort port) =>
        {
            string? hostError = NetworkHost.GetValidationError(host);
            if (hostError != null)
            {
                return Results.BadRequest(hostError);
            }
            await handler.ReconfigureNetworkDevice(id, host, port).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/fail-lane-status", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane, [FromQuery] bool desiredStatus, [FromQuery] string reason) =>
        {
            await handler.FailLaneStatusConfiguration(id, (byte)lane, desiredStatus, reason).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/fail-frequency", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane, [FromQuery] int? bandId, [FromQuery] int frequencyInMHz, [FromQuery] string reason) =>
        {
            byte? band = bandId.HasValue ? (byte?)bandId.Value : null;
            await handler.FailLaneFrequencyTuning(id, (byte)lane, band, frequencyInMHz, reason).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/fail-entry-threshold", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane, [FromQuery] int threshold, [FromQuery] string reason) =>
        {
            await handler.FailLaneEntryThresholdConfiguration(id, (byte)lane, (ushort)threshold, reason).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/fail-exit-threshold", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane, [FromQuery] int threshold, [FromQuery] string reason) =>
        {
            await handler.FailLaneExitThresholdConfiguration(id, (byte)lane, (ushort)threshold, reason).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/request-pass-colour", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane, [FromQuery] uint colour) =>
        {
            await handler.RequestLanePassColour(id, (byte)lane, colour).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/confirm-pass-colour", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane, [FromQuery] uint colour) =>
        {
            await handler.ConfirmLanePassColour(id, (byte)lane, colour).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/fail-pass-colour", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane, [FromQuery] uint colour, [FromQuery] string reason) =>
        {
            await handler.FailLanePassColourConfiguration(id, (byte)lane, colour, reason).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/request-lane-detection", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane, [AsParameters] DetectionSettingsQuery query) =>
        {
            NodeDetectionSettings settings = query.ToSettings();
            string? error = settings.GetValidationError();
            if (error != null)
            {
                return Results.BadRequest(error);
            }
            await handler.RequestLaneDetection(id, (byte)lane, settings).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/confirm-lane-detection", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane, [AsParameters] DetectionSettingsQuery query) =>
        {
            await handler.ConfirmLaneDetection(id, (byte)lane, query.ToSettings()).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/fail-lane-detection", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane, [AsParameters] DetectionSettingsQuery query, [FromQuery] string reason) =>
        {
            await handler.FailLaneDetectionConfiguration(id, (byte)lane, query.ToSettings(), reason).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/reset-lane-detection", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane) =>
        {
            await handler.RequestLaneDetectionReset(id, (byte)lane).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/request-adc-attenuation", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int attenuation) =>
        {
            if (attenuation < 0 || attenuation > 3)
            {
                return Results.BadRequest("Attenuation must be between 0 and 3");
            }
            await handler.RequestAdcAttenuation(id, (byte)attenuation).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/confirm-adc-attenuation", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int attenuation) =>
        {
            await handler.ConfirmAdcAttenuation(id, (byte)attenuation).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/fail-adc-attenuation", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int attenuation, [FromQuery] string reason) =>
        {
            await handler.FailAdcAttenuationConfiguration(id, (byte)attenuation, reason).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/confirm-lane-count", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lanes) =>
        {
            if (lanes < 1 || lanes > 8)
            {
                return Results.BadRequest("Lanes must be between 1 and 8");
            }
            await handler.ConfirmLaneCount(id, (byte)lanes).ConfigureAwait(false);
            return Results.NoContent();
        });

        // Connects to a node that hasn't been added yet and reads how many lanes it has
        app.MapGet("/api/node/probe-network", async (INaeTimeNodeProbe probe, [FromQuery] string host, [FromQuery] ushort port, CancellationToken token) =>
        {
            NaeTimeNodeProbeResult result = await probe.ProbeNetworkNode(host, port, token).ConfigureAwait(false);
            return Results.Ok(result);
        });

        app.MapPost("/api/node/mark-connected", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id) =>
        {
            await handler.MarkAsConnected(id).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/mark-disconnected", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id) =>
        {
            await handler.MarkAsDisconnected(id).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/node/setup-lane", async (INaeTimeNodeCommandHandler handler, [FromQuery] Guid id, [FromQuery] int lane, [FromQuery] bool isEnabled, [FromQuery] int? bandId, [FromQuery] int frequencyInMHz) =>
        {
            byte? band = bandId.HasValue ? (byte?)bandId.Value : null;
            await handler.SetupLaneForSession(id, (byte)lane, isEnabled, band, frequencyInMHz).ConfigureAwait(false);
            return Results.NoContent();
        });
    }
}
