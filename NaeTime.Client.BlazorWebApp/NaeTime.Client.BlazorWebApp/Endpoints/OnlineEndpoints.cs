using NaeTime.Online.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Endpoints;

public static class OnlineEndpoints
{
    public record LinkRequest(Guid OnlineSessionId);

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

    public static void MapOnlineEndpoints(this WebApplication app)
    {
        app.MapGet("/api/online/account", async (IOnlineQueryHandler handler) => Results.Ok(await handler.GetAccountStatus().ConfigureAwait(false)));
        app.MapPost("/api/online/connect", (IOnlineCommandHandler handler) => Run(async () => Results.Ok(await handler.Connect().ConfigureAwait(false))));
        app.MapPost("/api/online/disconnect", (IOnlineCommandHandler handler) => Run(async () =>
        {
            await handler.Disconnect().ConfigureAwait(false);
            return Results.NoContent();
        }));

        app.MapGet("/api/online/sessions", (IOnlineQueryHandler handler) => Run(async () => Results.Ok(await handler.GetOnlineSessions().ConfigureAwait(false))));

        app.MapGet("/api/online/links", async (IOnlineQueryHandler handler) => Results.Ok(await handler.GetSessionLinks().ConfigureAwait(false)));
        app.MapGet("/api/online/links/{sessionId:guid}", async (Guid sessionId, IOnlineQueryHandler handler)
            => await handler.GetSessionLink(sessionId).ConfigureAwait(false) is OnlineSessionLinkDetails link ? Results.Ok(link) : Results.NotFound());
        app.MapPost("/api/online/links/{sessionId:guid}", (Guid sessionId, LinkRequest request, IOnlineCommandHandler handler) => Run(async () =>
        {
            await handler.LinkSession(sessionId, request.OnlineSessionId).ConfigureAwait(false);
            return Results.NoContent();
        }));
        app.MapDelete("/api/online/links/{sessionId:guid}", (Guid sessionId, IOnlineCommandHandler handler) => Run(async () =>
        {
            await handler.UnlinkSession(sessionId).ConfigureAwait(false);
            return Results.NoContent();
        }));
        app.MapPost("/api/online/links/{sessionId:guid}/sync", (Guid sessionId, IOnlineCommandHandler handler) => Run(async () =>
        {
            await handler.SyncSession(sessionId).ConfigureAwait(false);
            return Results.NoContent();
        }));
    }
}
