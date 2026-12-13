using NaeTime.Online.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Endpoints;

public static class OnlineEndpoints
{
    public record PublishRequest(Guid ClubId);
    public record StartRequest(Guid TrackId);

    /// <summary>Runs a command or query, returning why it failed (not signed in, NaeTime Online unreachable or refusing) as a bad request.</summary>
    private static async Task<IResult> Run(Func<Task<IResult>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or HttpRequestException)
        {
            string message = ex is ArgumentException { ParamName: string name } ? ex.Message.Replace($" (Parameter '{name}')", string.Empty) : ex.Message;
            return Results.BadRequest(message);
        }
    }

    private static Task<IResult> Run(Func<Task> action) => Run(async () =>
    {
        await action().ConfigureAwait(false);
        return Results.NoContent();
    });

    public static void MapOnlineEndpoints(this WebApplication app)
    {
        app.MapGet("/api/online/account", async (IOnlineQueryHandler handler) => Results.Ok(await handler.GetAccountStatus().ConfigureAwait(false)));
        app.MapPost("/api/online/connect", (IOnlineCommandHandler handler) => Run(async () => Results.Ok(await handler.Connect().ConfigureAwait(false))));
        app.MapPost("/api/online/disconnect", (IOnlineCommandHandler handler) => Run(() => handler.Disconnect()));

        app.MapGet("/api/online/clubs", (IOnlineQueryHandler handler) => Run(async () => Results.Ok(await handler.GetClubs().ConfigureAwait(false))));

        // Sessions scheduled in NaeTime Online, which can be started here.
        app.MapGet("/api/online/sessions", (IOnlineQueryHandler handler) => Run(async () => Results.Ok(await handler.GetOnlineSessions().ConfigureAwait(false))));
        app.MapPost("/api/online/sessions/{onlineSessionId:guid}/start", (Guid onlineSessionId, StartRequest request, IOnlineCommandHandler handler)
            => Run(() => handler.StartOnlineSession(onlineSessionId, request.TrackId)));

        // Sessions here that are published to NaeTime Online.
        app.MapGet("/api/online/links", async (IOnlineQueryHandler handler) => Results.Ok(await handler.GetSessionLinks().ConfigureAwait(false)));
        app.MapGet("/api/online/links/{sessionId:guid}", async (Guid sessionId, IOnlineQueryHandler handler)
            => await handler.GetSessionLink(sessionId).ConfigureAwait(false) is OnlineSessionLinkDetails link ? Results.Ok(link) : Results.NotFound());
        app.MapPost("/api/online/links/{sessionId:guid}", (Guid sessionId, PublishRequest request, IOnlineCommandHandler handler)
            => Run(() => handler.PublishSession(sessionId, request.ClubId)));
        app.MapDelete("/api/online/links/{sessionId:guid}", (Guid sessionId, IOnlineCommandHandler handler) => Run(() => handler.StopSyncing(sessionId)));
        app.MapPost("/api/online/links/{sessionId:guid}/sync", (Guid sessionId, IOnlineCommandHandler handler) => Run(() => handler.SyncSession(sessionId)));
        // Brings the pilots who signed up for the session online into it here.
        app.MapPost("/api/online/links/{sessionId:guid}/pilots", (Guid sessionId, IOnlineCommandHandler handler)
            => Run(async () => Results.Ok(await handler.ImportSignedUpPilots(sessionId).ConfigureAwait(false))));
    }
}
