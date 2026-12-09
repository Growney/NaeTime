using NaeTime.Query.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Endpoints;

public static class ClockSyncEndpoints
{
    public static void MapClockSyncEndpoints(this WebApplication app)
    {
        // GET /api/hardware/clock-sync
        app.MapGet("/api/hardware/clock-sync", async (IClockSyncQueryHandler handler) =>
            Results.Ok(await handler.GetTimerClockSync().ConfigureAwait(false)));

        // GET /api/hardware/clock-sync/passes
        app.MapGet("/api/hardware/clock-sync/passes", async (IClockSyncQueryHandler handler) =>
            Results.Ok(await handler.GetRecentPasses().ConfigureAwait(false)));
    }
}
