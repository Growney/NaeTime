using Microsoft.AspNetCore.Mvc;
using NaeTime.Command.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Endpoints;

public static class TuningCommandEndpoints
{
    /// <summary>Runs a command, returning why it was refused (a bad value, or e.g. deleting the active profile) as a bad request.</summary>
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
        catch (InvalidOperationException ex)
        {
            return Results.BadRequest(ex.Message);
        }
    }

    public static void MapTuningCommandHandlerEndpoints(this WebApplication app)
    {
        app.MapPost("/api/tuning/create", (ITuningCommandHandler handler, [FromQuery] Guid id, [FromQuery] string name)
            => Run(() => handler.CreateProfile(id, name)));

        app.MapPost("/api/tuning/copy", (ITuningCommandHandler handler, [FromQuery] Guid sourceId, [FromQuery] Guid id, [FromQuery] string name)
            => Run(() => handler.CopyProfile(sourceId, id, name)));

        app.MapPost("/api/tuning/rename", (ITuningCommandHandler handler, [FromQuery] Guid id, [FromQuery] string name)
            => Run(() => handler.RenameProfile(id, name)));

        app.MapPost("/api/tuning/delete", (ITuningCommandHandler handler, [FromQuery] Guid id)
            => Run(() => handler.DeleteProfile(id)));

        app.MapPost("/api/tuning/activate", (ITuningCommandHandler handler, [FromQuery] Guid id)
            => Run(() => handler.ActivateProfile(id)));

        app.MapPost("/api/tuning/deactivate", (ITuningCommandHandler handler)
            => Run(handler.DeactivateProfile));

        app.MapPost("/api/tuning/node-defaults", (ITuningCommandHandler handler, [FromQuery] Guid profileId, [FromBody] NodeTuning tuning)
            => Run(() => handler.SetNaeTimeNodeDefaults(profileId, tuning)));

        app.MapPost("/api/tuning/node-lane-defaults", (ITuningCommandHandler handler, [FromQuery] Guid profileId, [FromBody] NodeLaneTuning tuning)
            => Run(() => handler.SetNaeTimeNodeLaneDefaults(profileId, tuning)));

        app.MapPost("/api/tuning/laprf-lane-defaults", (ITuningCommandHandler handler, [FromQuery] Guid profileId, [FromBody] LapRFLaneTuning tuning)
            => Run(() => handler.SetImmersionRCLapRFLaneDefaults(profileId, tuning)));

        app.MapPost("/api/tuning/node-override", (ITuningCommandHandler handler, [FromQuery] Guid profileId, [FromQuery] Guid timerId, [FromBody] NodeTuning tuning)
            => Run(() => handler.SetNaeTimeNodeOverride(profileId, timerId, tuning)));

        app.MapPost("/api/tuning/clear-node-override", (ITuningCommandHandler handler, [FromQuery] Guid profileId, [FromQuery] Guid timerId)
            => Run(() => handler.ClearNaeTimeNodeOverride(profileId, timerId)));

        app.MapPost("/api/tuning/node-lane-override", (ITuningCommandHandler handler, [FromQuery] Guid profileId, [FromQuery] Guid timerId, [FromQuery] byte lane, [FromBody] NodeLaneTuning tuning)
            => Run(() => handler.SetNaeTimeNodeLaneOverride(profileId, timerId, lane, tuning)));

        app.MapPost("/api/tuning/clear-node-lane-override", (ITuningCommandHandler handler, [FromQuery] Guid profileId, [FromQuery] Guid timerId, [FromQuery] byte lane)
            => Run(() => handler.ClearNaeTimeNodeLaneOverride(profileId, timerId, lane)));

        app.MapPost("/api/tuning/laprf-lane-override", (ITuningCommandHandler handler, [FromQuery] Guid profileId, [FromQuery] Guid timerId, [FromQuery] byte lane, [FromBody] LapRFLaneTuning tuning)
            => Run(() => handler.SetImmersionRCLapRFLaneOverride(profileId, timerId, lane, tuning)));

        app.MapPost("/api/tuning/clear-laprf-lane-override", (ITuningCommandHandler handler, [FromQuery] Guid profileId, [FromQuery] Guid timerId, [FromQuery] byte lane)
            => Run(() => handler.ClearImmersionRCLapRFLaneOverride(profileId, timerId, lane)));

        app.MapPost("/api/tuning/node-pilot-override", (ITuningCommandHandler handler, [FromQuery] Guid profileId, [FromQuery] Guid pilotId, [FromBody] NodeLaneTuning tuning)
            => Run(() => handler.SetNaeTimeNodePilotOverride(profileId, pilotId, tuning)));

        app.MapPost("/api/tuning/clear-node-pilot-override", (ITuningCommandHandler handler, [FromQuery] Guid profileId, [FromQuery] Guid pilotId)
            => Run(() => handler.ClearNaeTimeNodePilotOverride(profileId, pilotId)));

        app.MapPost("/api/tuning/laprf-pilot-override", (ITuningCommandHandler handler, [FromQuery] Guid profileId, [FromQuery] Guid pilotId, [FromBody] LapRFLaneTuning tuning)
            => Run(() => handler.SetImmersionRCLapRFPilotOverride(profileId, pilotId, tuning)));

        app.MapPost("/api/tuning/clear-laprf-pilot-override", (ITuningCommandHandler handler, [FromQuery] Guid profileId, [FromQuery] Guid pilotId)
            => Run(() => handler.ClearImmersionRCLapRFPilotOverride(profileId, pilotId)));

        app.MapPost("/api/tuning/fpvgate-lane-defaults", (ITuningCommandHandler handler, [FromQuery] Guid profileId, [FromBody] GateLaneTuning tuning)
            => Run(() => handler.SetFPVGateLaneDefaults(profileId, tuning)));

        app.MapPost("/api/tuning/fpvgate-lane-override", (ITuningCommandHandler handler, [FromQuery] Guid profileId, [FromQuery] Guid timerId, [FromQuery] byte lane, [FromBody] GateLaneTuning tuning)
            => Run(() => handler.SetFPVGateLaneOverride(profileId, timerId, lane, tuning)));

        app.MapPost("/api/tuning/clear-fpvgate-lane-override", (ITuningCommandHandler handler, [FromQuery] Guid profileId, [FromQuery] Guid timerId, [FromQuery] byte lane)
            => Run(() => handler.ClearFPVGateLaneOverride(profileId, timerId, lane)));

        app.MapPost("/api/tuning/fpvgate-pilot-override", (ITuningCommandHandler handler, [FromQuery] Guid profileId, [FromQuery] Guid pilotId, [FromBody] GateLaneTuning tuning)
            => Run(() => handler.SetFPVGatePilotOverride(profileId, pilotId, tuning)));

        app.MapPost("/api/tuning/clear-fpvgate-pilot-override", (ITuningCommandHandler handler, [FromQuery] Guid profileId, [FromQuery] Guid pilotId)
            => Run(() => handler.ClearFPVGatePilotOverride(profileId, pilotId)));
    }
}
