using NaeTime.Query.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Endpoints;

public static class TuningQueryEndpoints
{
    public static void MapTuningQueryHandlerEndpoints(this WebApplication app)
    {
        app.MapGet("/api/tuning/profiles", async (ITuningQueryHandler handler)
            => Results.Ok(await handler.GetProfiles().ConfigureAwait(false)));

        app.MapGet("/api/tuning/profile/{id:guid}", async (Guid id, ITuningQueryHandler handler) =>
        {
            var profile = await handler.GetProfile(id).ConfigureAwait(false);
            return profile is null ? Results.NotFound() : Results.Ok(profile);
        });

        // Not found when no profile is active
        app.MapGet("/api/tuning/active", async (ITuningQueryHandler handler) =>
        {
            var profile = await handler.GetActiveProfile().ConfigureAwait(false);
            return profile is null ? Results.NotFound() : Results.Ok(profile);
        });
    }
}
