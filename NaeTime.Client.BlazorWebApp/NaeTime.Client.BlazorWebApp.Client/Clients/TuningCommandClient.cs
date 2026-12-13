using System.Net.Http.Json;
using NaeTime.Command.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Client.Clients;

public class TuningCommandClient : ITuningCommandHandler
{
    private readonly HttpClient _http;

    public TuningCommandClient(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    /// <exception cref="InvalidOperationException">The server refused the command; the message says why.</exception>
    private static async Task EnsureSuccess(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }
        string reason = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        reason = reason.Trim().Trim('"');
        throw new InvalidOperationException(string.IsNullOrWhiteSpace(reason) ? $"The server refused it ({(int)response.StatusCode})" : reason);
    }

    private async Task PostAsync(string url)
    {
        using HttpResponseMessage response = await _http.PostAsync(url, null).ConfigureAwait(false);
        await EnsureSuccess(response).ConfigureAwait(false);
    }

    private async Task PostAsync<T>(string url, T body)
    {
        using HttpResponseMessage response = await _http.PostAsJsonAsync(url, body).ConfigureAwait(false);
        await EnsureSuccess(response).ConfigureAwait(false);
    }

    private static string Escape(string value) => Uri.EscapeDataString(value);

    public Task CreateProfile(Guid id, string name) => PostAsync($"/api/tuning/create?id={id}&name={Escape(name)}");
    public Task CopyProfile(Guid sourceId, Guid id, string name) => PostAsync($"/api/tuning/copy?sourceId={sourceId}&id={id}&name={Escape(name)}");
    public Task RenameProfile(Guid id, string name) => PostAsync($"/api/tuning/rename?id={id}&name={Escape(name)}");
    public Task DeleteProfile(Guid id) => PostAsync($"/api/tuning/delete?id={id}");
    public Task ActivateProfile(Guid id) => PostAsync($"/api/tuning/activate?id={id}");
    public Task DeactivateProfile() => PostAsync("/api/tuning/deactivate");

    public Task SetNaeTimeNodeDefaults(Guid profileId, NodeTuning tuning)
        => PostAsync($"/api/tuning/node-defaults?profileId={profileId}", tuning);
    public Task SetNaeTimeNodeLaneDefaults(Guid profileId, NodeLaneTuning tuning)
        => PostAsync($"/api/tuning/node-lane-defaults?profileId={profileId}", tuning);
    public Task SetImmersionRCLapRFLaneDefaults(Guid profileId, LapRFLaneTuning tuning)
        => PostAsync($"/api/tuning/laprf-lane-defaults?profileId={profileId}", tuning);

    public Task SetNaeTimeNodeOverride(Guid profileId, Guid timerId, NodeTuning tuning)
        => PostAsync($"/api/tuning/node-override?profileId={profileId}&timerId={timerId}", tuning);
    public Task ClearNaeTimeNodeOverride(Guid profileId, Guid timerId)
        => PostAsync($"/api/tuning/clear-node-override?profileId={profileId}&timerId={timerId}");
    public Task SetNaeTimeNodeLaneOverride(Guid profileId, Guid timerId, byte lane, NodeLaneTuning tuning)
        => PostAsync($"/api/tuning/node-lane-override?profileId={profileId}&timerId={timerId}&lane={lane}", tuning);
    public Task ClearNaeTimeNodeLaneOverride(Guid profileId, Guid timerId, byte lane)
        => PostAsync($"/api/tuning/clear-node-lane-override?profileId={profileId}&timerId={timerId}&lane={lane}");
    public Task SetImmersionRCLapRFLaneOverride(Guid profileId, Guid timerId, byte lane, LapRFLaneTuning tuning)
        => PostAsync($"/api/tuning/laprf-lane-override?profileId={profileId}&timerId={timerId}&lane={lane}", tuning);
    public Task ClearImmersionRCLapRFLaneOverride(Guid profileId, Guid timerId, byte lane)
        => PostAsync($"/api/tuning/clear-laprf-lane-override?profileId={profileId}&timerId={timerId}&lane={lane}");

    public Task SetNaeTimeNodePilotOverride(Guid profileId, Guid pilotId, NodeLaneTuning tuning)
        => PostAsync($"/api/tuning/node-pilot-override?profileId={profileId}&pilotId={pilotId}", tuning);
    public Task ClearNaeTimeNodePilotOverride(Guid profileId, Guid pilotId)
        => PostAsync($"/api/tuning/clear-node-pilot-override?profileId={profileId}&pilotId={pilotId}");
    public Task SetImmersionRCLapRFPilotOverride(Guid profileId, Guid pilotId, LapRFLaneTuning tuning)
        => PostAsync($"/api/tuning/laprf-pilot-override?profileId={profileId}&pilotId={pilotId}", tuning);
    public Task ClearImmersionRCLapRFPilotOverride(Guid profileId, Guid pilotId)
        => PostAsync($"/api/tuning/clear-laprf-pilot-override?profileId={profileId}&pilotId={pilotId}");

    public Task SetFPVGateLaneDefaults(Guid profileId, GateLaneTuning tuning)
        => PostAsync($"/api/tuning/fpvgate-lane-defaults?profileId={profileId}", tuning);
    public Task SetFPVGateLaneOverride(Guid profileId, Guid timerId, byte lane, GateLaneTuning tuning)
        => PostAsync($"/api/tuning/fpvgate-lane-override?profileId={profileId}&timerId={timerId}&lane={lane}", tuning);
    public Task ClearFPVGateLaneOverride(Guid profileId, Guid timerId, byte lane)
        => PostAsync($"/api/tuning/clear-fpvgate-lane-override?profileId={profileId}&timerId={timerId}&lane={lane}");
    public Task SetFPVGatePilotOverride(Guid profileId, Guid pilotId, GateLaneTuning tuning)
        => PostAsync($"/api/tuning/fpvgate-pilot-override?profileId={profileId}&pilotId={pilotId}", tuning);
    public Task ClearFPVGatePilotOverride(Guid profileId, Guid pilotId)
        => PostAsync($"/api/tuning/clear-fpvgate-pilot-override?profileId={profileId}&pilotId={pilotId}");
}
