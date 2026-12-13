using Microsoft.AspNetCore.Mvc;
using NaeTime.Command.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Endpoints;

public static class PilotCommandEndpoints
{
    /// <summary>Runs a command, answering with why it was refused (such as an email address another pilot has) as a bad request.</summary>
    public static async Task<IResult> Run(Func<Task> command)
    {
        try
        {
            await command().ConfigureAwait(false);
            return Results.NoContent();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return Results.BadRequest(ex is ArgumentException { ParamName: string name } ? ex.Message.Replace($" (Parameter '{name}')", string.Empty) : ex.Message);
        }
    }

    public static void MapPilotCommandHandlerEndpoints(this WebApplication app)
    {
        app.MapPost("/api/pilot/create", (IPilotCommandHandler handler, [FromQuery] Guid id, [FromQuery] string? firstName, [FromQuery] string? lastName, [FromQuery] string? callSign, [FromQuery] string? bindingPhrase, [FromQuery] string? colour, [FromQuery] string? email)
            => Run(() => handler.CreatePilot(id, firstName, lastName, callSign, bindingPhrase, colour, email)));

        app.MapPost("/api/pilot/change-email", (IPilotCommandHandler handler, [FromQuery] Guid id, [FromQuery] string? email)
            => Run(() => handler.ChangePilotEmail(id, email)));

        app.MapPost("/api/pilot/link-online", (IPilotCommandHandler handler, [FromQuery] Guid id, [FromQuery] Guid? onlinePilotId)
            => Run(() => handler.LinkOnlinePilot(id, onlinePilotId)));

        app.MapPost("/api/pilot/rename", async (IPilotCommandHandler handler, [FromQuery] Guid id, [FromQuery] string? firstName, [FromQuery] string? lastName) =>
        {
            await handler.RenamePilot(id, firstName, lastName).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/pilot/change-callsign", async (IPilotCommandHandler handler, [FromQuery] Guid id, [FromQuery] string? callSign) =>
        {
            await handler.ChangePilotCallsign(id, callSign).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/pilot/change-colour", async (IPilotCommandHandler handler, [FromQuery] Guid id, [FromQuery] string? colour) =>
        {
            await handler.ChangePilotColour(id, colour).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/pilot/change-binding", async (IPilotCommandHandler handler, [FromQuery] Guid id, [FromQuery] string bindingPhrase) =>
        {
            await handler.ChangePilotBindingPhrase(id, bindingPhrase).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/api/pilot/remove-binding", async (IPilotCommandHandler handler, [FromQuery] Guid id) =>
        {
            await handler.RemovePilotBindingPhrase(id).ConfigureAwait(false);
            return Results.NoContent();
        });
    }
}
