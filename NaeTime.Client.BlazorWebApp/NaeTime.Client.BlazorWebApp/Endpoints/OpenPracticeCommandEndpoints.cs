using Microsoft.AspNetCore.Mvc;
using NaeTime.Command.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Endpoints;

public static class OpenPracticeCommandEndpoints
{
    public static void MapOpenPracticeCommandHandlerEndpoints(this WebApplication app)
    {
        app.MapPost("/api/openpractice/schedule", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid id, [FromQuery] Guid trackId, [FromQuery] string name, [FromQuery] double? minimumLapTimeInMs, [FromQuery] double? maximumLapTimeInMs) =>
        {
            TimeSpan? minimumLapTime = minimumLapTimeInMs.HasValue ? TimeSpan.FromMilliseconds(minimumLapTimeInMs.Value) : null;
            TimeSpan? maximumLapTime = maximumLapTimeInMs.HasValue ? TimeSpan.FromMilliseconds(maximumLapTimeInMs.Value) : null;
            await handler.ScheduleSession(id, trackId, name, minimumLapTime, maximumLapTime).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/clone", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid newId, [FromQuery] Guid existingId, [FromQuery] string newName) =>
        {
            await handler.CloneSession(newId, existingId, newName).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/clone-newtrack", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid newId, [FromQuery] Guid existingId, [FromQuery] string newName, [FromQuery] Guid trackId) =>
        {
            await handler.CloneSessionOnNewTrack(newId, existingId, newName, trackId).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/rename", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] string name) =>
        {
            await handler.RenameSession(sessionId, name).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/disable-lane", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] int lane) =>
        {
            await handler.DisableLane(sessionId, (byte)lane).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/enable-lane", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] int lane) =>
        {
            await handler.EnableLane(sessionId, (byte)lane).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/tune-lane", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] int lane, [FromQuery] int? bandId, [FromQuery] int frequencyInMhz) =>
        {
            byte? band = bandId.HasValue ? (byte?)bandId.Value : null;
            await handler.TuneLane(sessionId, (byte)lane, band, frequencyInMhz).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/set-lane-pilot", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] int lane, [FromQuery] Guid pilotId) =>
        {
            await handler.SetLanePilot(sessionId, (byte)lane, pilotId).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/reset-lane-pilot", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] int lane) =>
        {
            await handler.ResetLanePilot(sessionId, (byte)lane).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/swap-lane-pilot", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] int fromLane, [FromQuery] int toLane) =>
        {
            await handler.SwapLanePilot(sessionId, (byte)fromLane, (byte)toLane).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/set-minimum-lap-time", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] double minimumLapTimeInMs) =>
        {
            await handler.SetMinimumLapTime(sessionId, TimeSpan.FromMilliseconds(minimumLapTimeInMs)).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/reset-minimum-lap-time", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId) =>
        {
            await handler.ResetMinimumLapTime(sessionId).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/set-maximum-lap-time", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] double maximumLapTimeInMs) =>
        {
            await handler.SetMaximumLapTime(sessionId, TimeSpan.FromMilliseconds(maximumLapTimeInMs)).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/reset-maximum-lap-time", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId) =>
        {
            await handler.ResetMaximumLapTime(sessionId).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/set-pilot-minimum-lap-time", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] Guid pilotId, [FromQuery] double minimumLapTimeInMs) =>
        {
            await handler.SetPilotMinimumLapTime(sessionId, pilotId, TimeSpan.FromMilliseconds(minimumLapTimeInMs)).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/reset-pilot-minimum-lap-time", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] Guid pilotId) =>
        {
            await handler.ResetPilotMinimumLapTime(sessionId, pilotId).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/set-pilot-maximum-lap-time", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] Guid pilotId, [FromQuery] double maximumLapTimeInMs) =>
        {
            await handler.SetPilotMaximumLapTime(sessionId, pilotId, TimeSpan.FromMilliseconds(maximumLapTimeInMs)).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/reset-pilot-maximum-lap-time", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] Guid pilotId) =>
        {
            await handler.ResetPilotMaximumLapTime(sessionId, pilotId).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/mark-end-of-pilot-pack", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] Guid pilotId, [FromQuery] Guid packEndId, [FromQuery] long softwareTime, [FromQuery] DateTime utcTime) =>
        {
            await handler.MarkEndOfPilotPack(sessionId, pilotId, packEndId, softwareTime, utcTime).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/mark-end-of-pilot-pack-now", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] Guid pilotId, [FromQuery] Guid packEndId) =>
        {
            await handler.MarkEndOfPilotPackNow(sessionId, pilotId, packEndId).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/remove-end-of-pilot-pack", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] Guid pilotId, [FromQuery] Guid packEndId) =>
        {
            await handler.RemoveEndOfPilotPack(sessionId, pilotId, packEndId).ConfigureAwait(false);
            return Results.NoContent();
        });
    }
}
