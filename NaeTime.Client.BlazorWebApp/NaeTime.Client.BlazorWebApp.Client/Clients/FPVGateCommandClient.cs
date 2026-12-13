using System.Net.Http.Json;
using NaeTime.Command.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Client.Clients;

public class FPVGateCommandClient : IFPVGateCommandHandler
{
    private readonly HttpClient _http;

    public FPVGateCommandClient(HttpClient http)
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

    private static string Band(byte? bandId) => bandId.HasValue ? $"&bandId={bandId.Value}" : string.Empty;

    public Task RegisterNetworkGate(Guid id, string name, string host, ushort port, byte lanes)
        => PostAsync($"/api/fpvgate/register?id={id}&name={Escape(name)}&host={Escape(host)}&port={port}&lanes={lanes}");

    public Task ReconfigureNetworkDevice(Guid id, string host, ushort port)
        => PostAsync($"/api/fpvgate/reconfigure?id={id}&host={Escape(host)}&port={port}");

    public Task RenameDevice(Guid id, string name)
        => PostAsync($"/api/fpvgate/rename?id={id}&name={Escape(name)}");

    public Task RequestLaneSettings(Guid id, byte lane, GateLaneSettings settings)
        => PostAsync($"/api/fpvgate/request-lane-settings?id={id}&lane={lane}", settings);

    public Task ConfirmLaneSettings(Guid id, byte lane, GateLaneSettings settings)
        => PostAsync($"/api/fpvgate/confirm-lane-settings?id={id}&lane={lane}", settings);

    public Task FailLaneSettings(Guid id, byte lane, GateLaneSettings settings, string reason)
        => PostAsync($"/api/fpvgate/fail-lane-settings?id={id}&lane={lane}&reason={Escape(reason)}", settings);

    public Task SetupLaneForSession(Guid id, byte lane, bool isEnabled, byte? bandId, int frequencyInMHz)
        => PostAsync($"/api/fpvgate/setup-lane?id={id}&lane={lane}&isEnabled={isEnabled.ToString().ToLowerInvariant()}&frequencyInMHz={frequencyInMHz}{Band(bandId)}");

    public Task RequestLaneStatus(Guid id, byte lane, bool isEnabled)
        => PostAsync($"/api/fpvgate/request-lane-status?id={id}&lane={lane}&isEnabled={isEnabled.ToString().ToLowerInvariant()}");

    public Task RequestLaneFrequency(Guid id, byte lane, byte? bandId, int frequencyInMHz)
        => PostAsync($"/api/fpvgate/request-frequency?id={id}&lane={lane}&frequencyInMHz={frequencyInMHz}{Band(bandId)}");

    public Task RequestLaneEntryThreshold(Guid id, byte lane, byte threshold)
        => PostAsync($"/api/fpvgate/request-entry-threshold?id={id}&lane={lane}&threshold={threshold}");

    public Task RequestLaneExitThreshold(Guid id, byte lane, byte threshold)
        => PostAsync($"/api/fpvgate/request-exit-threshold?id={id}&lane={lane}&threshold={threshold}");

    public Task ConfirmLaneCount(Guid id, byte lanes)
        => PostAsync($"/api/fpvgate/confirm-lane-count?id={id}&lanes={lanes}");

    public Task MarkAsConnected(Guid id)
        => PostAsync($"/api/fpvgate/mark-connected?id={id}");

    public Task MarkAsDisconnected(Guid id)
        => PostAsync($"/api/fpvgate/mark-disconnected?id={id}");

    public Task MarkConfigurationUnconfirmed(Guid id)
        => PostAsync($"/api/fpvgate/mark-configuration-unconfirmed?id={id}");
}
