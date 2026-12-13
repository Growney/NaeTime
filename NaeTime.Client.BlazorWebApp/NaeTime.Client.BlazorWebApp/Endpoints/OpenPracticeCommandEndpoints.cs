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

        app.MapPost("/api/openpractice/add-pilot", (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] Guid pilotId)
            => PilotCommandEndpoints.Run(() => handler.AddPilot(sessionId, pilotId)));

        app.MapPost("/api/openpractice/remove-pilot", (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] Guid pilotId)
            => PilotCommandEndpoints.Run(() => handler.RemovePilot(sessionId, pilotId)));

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

        app.MapPost("/api/openpractice/mark-end-of-pilot-pack", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] Guid pilotId, [FromQuery] Guid packEndId, [FromQuery] DateTime utcTime) =>
        {
            await handler.MarkEndOfPilotPack(sessionId, pilotId, packEndId, utcTime.ToUniversalTime()).ConfigureAwait(false);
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

        app.MapPost("/api/openpractice/start-race", async (IOpenPracticeCommandHandler handler, [FromBody] StartRaceRequest request) =>
        {
            try
            {
                await handler.StartRace(request.SessionId, request.RaceId, request.Lanes, request.LapCount, TimeSpan.FromMilliseconds(request.CountdownInMs)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is System.ComponentModel.DataAnnotations.ValidationException or InvalidOperationException or ArgumentException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/finish-race", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] Guid raceId) =>
        {
            await handler.FinishRace(sessionId, raceId).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/add-race-pass", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] Guid raceId, [FromQuery] Guid pilotId, [FromQuery] Guid detectionId, [FromQuery] double raceTimeInMs) =>
        {
            try
            {
                await handler.AddRacePass(sessionId, raceId, pilotId, detectionId, TimeSpan.FromMilliseconds(raceTimeInMs)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is System.ComponentModel.DataAnnotations.ValidationException or InvalidOperationException or ArgumentException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
            return Results.NoContent();
        });

        // utcTimeMs is milliseconds since the Unix epoch, so the time can't be misread in another time zone; hardwareTime is the
        // timer's own clock in microseconds, when the detection was placed against it, and clockEpoch the run of that clock.
        app.MapPost("/api/openpractice/add-lane-detection", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] int lane, [FromQuery] Guid timerId, [FromQuery] Guid pilotId, [FromQuery] Guid detectionId, [FromQuery] long utcTimeMs, [FromQuery] ulong? hardwareTime, [FromQuery] uint? clockEpoch) =>
        {
            try
            {
                await handler.AddLaneDetection(sessionId, (byte)lane, timerId, pilotId, detectionId, DateTimeOffset.FromUnixTimeMilliseconds(utcTimeMs).UtcDateTime, hardwareTime, clockEpoch).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is System.ComponentModel.DataAnnotations.ValidationException or InvalidOperationException or ArgumentException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
            return Results.NoContent();
        });

        // utcTimeMs is milliseconds since the Unix epoch; hardwareTime and clockEpoch as for add-lane-detection.
        app.MapPost("/api/openpractice/add-race-lane-detection", async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] Guid raceId, [FromQuery] int lane, [FromQuery] Guid timerId, [FromQuery] Guid detectionId, [FromQuery] long utcTimeMs, [FromQuery] ulong? hardwareTime, [FromQuery] uint? clockEpoch) =>
        {
            try
            {
                await handler.AddRaceLaneDetection(sessionId, raceId, (byte)lane, timerId, detectionId, DateTimeOffset.FromUnixTimeMilliseconds(utcTimeMs).UtcDateTime, hardwareTime, clockEpoch).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is System.ComponentModel.DataAnnotations.ValidationException or InvalidOperationException or ArgumentException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
            return Results.NoContent();
        });

        app.MapPost("/api/openpractice/cancel-race",async (IOpenPracticeCommandHandler handler, [FromQuery] Guid sessionId, [FromQuery] Guid raceId) =>
        {
            await handler.CancelRace(sessionId, raceId).ConfigureAwait(false);
            return Results.NoContent();
        });
    }
}

public record StartRaceRequest(Guid SessionId, Guid RaceId, IReadOnlyList<OpenPracticeRaceLaneSetup> Lanes, uint LapCount, double CountdownInMs);
