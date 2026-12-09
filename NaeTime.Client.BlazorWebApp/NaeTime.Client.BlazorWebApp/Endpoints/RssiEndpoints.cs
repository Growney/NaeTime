using Microsoft.AspNetCore.Mvc;
using NaeTime.Command.Abstractions;
using NaeTime.Query.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Endpoints;

public static class RssiEndpoints
{
    public static void MapRssiEndpoints(this WebApplication app)
    {
        // GET /api/rssi/storage
        app.MapGet("/api/rssi/storage", async (IRssiQueryHandler handler) =>
            Results.Ok(await handler.GetRssiStorage().ConfigureAwait(false)));

        // POST /api/rssi/practice-buffer?seconds=180
        app.MapPost("/api/rssi/practice-buffer", async (IRssiCommandHandler handler, [FromQuery] long seconds) =>
        {
            try
            {
                await handler.SetRssiPracticeBufferLength(TimeSpan.FromSeconds(seconds)).ConfigureAwait(false);
                return Results.NoContent();
            }
            catch (ArgumentOutOfRangeException ex)
            {
                return Results.BadRequest(ex.Message);
            }
        });

        // GET /api/rssi/session/{sessionId}/races
        app.MapGet("/api/rssi/session/{sessionId:guid}/races", async (Guid sessionId, IRssiQueryHandler handler) =>
            Results.Ok(await handler.GetSessionRaceRssi(sessionId).ConfigureAwait(false)));

        // GET /api/rssi/session/{sessionId}/lane/{lane}/periods
        app.MapGet("/api/rssi/session/{sessionId:guid}/lane/{lane:int}/periods", async (Guid sessionId, int lane, IRssiQueryHandler handler) =>
            Results.Ok(await handler.GetSessionLaneRssiPeriods(sessionId, (byte)lane).ConfigureAwait(false)));

        // GET /api/rssi/session/{sessionId}/lane/{lane}?fromMs=...&toMs=... (milliseconds since the Unix epoch)
        app.MapGet("/api/rssi/session/{sessionId:guid}/lane/{lane:int}", async (Guid sessionId, int lane, [FromQuery] long fromMs, [FromQuery] long toMs, IRssiQueryHandler handler) =>
            Results.Ok(await handler.GetSessionLaneRssi(sessionId, (byte)lane,
                DateTimeOffset.FromUnixTimeMilliseconds(fromMs).UtcDateTime,
                DateTimeOffset.FromUnixTimeMilliseconds(toMs).UtcDateTime).ConfigureAwait(false)));

        // GET /api/rssi/session/{sessionId}/lane/{lane}/detection?fromMs=...&toMs=... (milliseconds since the Unix epoch)
        app.MapGet("/api/rssi/session/{sessionId:guid}/lane/{lane:int}/detection", async (Guid sessionId, int lane, [FromQuery] long fromMs, [FromQuery] long toMs, IRssiQueryHandler handler) =>
            Results.Ok(await handler.GetSessionLaneDetection(sessionId, (byte)lane,
                DateTimeOffset.FromUnixTimeMilliseconds(fromMs).UtcDateTime,
                DateTimeOffset.FromUnixTimeMilliseconds(toMs).UtcDateTime).ConfigureAwait(false)));

        // GET /api/rssi/race/{raceId}?lane=1
        app.MapGet("/api/rssi/race/{raceId:guid}", async (Guid raceId, [FromQuery] int? lane, IRssiQueryHandler handler) =>
            Results.Ok(await handler.GetRaceRssi(raceId, (byte?)lane).ConfigureAwait(false)));

        app.MapPost("/api/rssi/delete-race", async (IRssiCommandHandler handler, [FromQuery] Guid raceId) =>
        {
            await handler.DeleteRaceRssi(raceId).ConfigureAwait(false);
            return Results.NoContent();
        });
    }
}
