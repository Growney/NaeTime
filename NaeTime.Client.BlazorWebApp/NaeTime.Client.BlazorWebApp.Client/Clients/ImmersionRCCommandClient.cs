using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using NaeTime.Command.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Client.Clients;

public class ImmersionRCCommandClient : IImmersionRCLapRFCommandHandler
{
    private readonly HttpClient _http;

    public ImmersionRCCommandClient(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    private async Task PostNoContentAsync(string url)
    {
        using var res = await _http.PostAsync(url, null).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();
    }

    private async Task PostNoContentAsync<T>(string url, T body)
    {
        using var res = await _http.PostAsJsonAsync(url, body).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();
    }

    public Task RegisterNetworkLapRF8Channel(Guid id, string name, IPAddress address, ushort port)
    {
        var url = $"/api/immersionrc/register?id={id}&name={Uri.EscapeDataString(name)}&address={Uri.EscapeDataString(address.ToString())}&port={port}";
        return PostNoContentAsync(url);
    }

    public Task ReconfigureNetworkDevice(Guid id, IPAddress address, ushort port)
    {
        var url = $"/api/immersionrc/reconfigure?id={id}&address={Uri.EscapeDataString(address.ToString())}&port={port}";
        return PostNoContentAsync(url);
    }

    public Task RenameDevice(Guid id, string name)
    {
        var url = $"/api/immersionrc/rename?id={id}&name={Uri.EscapeDataString(name)}";
        return PostNoContentAsync(url);
    }

    public Task RequestLaneSettings(Guid id, byte lane, LapRFLaneSettings settings)
        => PostNoContentAsync($"/api/immersionrc/request-lane-settings?id={id}&lane={lane}", settings);

    public Task ConfirmLaneSettings(Guid id, byte lane, LapRFLaneSettings settings)
        => PostNoContentAsync($"/api/immersionrc/confirm-lane-settings?id={id}&lane={lane}", settings);

    public Task FailLaneSettings(Guid id, byte lane, LapRFLaneSettings settings, string reason)
        => PostNoContentAsync($"/api/immersionrc/fail-lane-settings?id={id}&lane={lane}&reason={Uri.EscapeDataString(reason)}", settings);

    public Task SetupLaneForSession(Guid id, byte lane, bool isEnabled, byte? bandId, int frequencyInMHz)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"/api/immersionrc/setup-lane?id={id}&lane={lane}&isEnabled={isEnabled.ToString().ToLowerInvariant()}&frequencyInMHz={frequencyInMHz}");
        if (bandId.HasValue) sb.Append($"&bandId={bandId.Value}");
        return PostNoContentAsync(sb.ToString());
    }

    public Task RequestLaneStatus(Guid id, byte lane, bool isEnabled)
    {
        var url = $"/api/immersionrc/request-lane-status?id={id}&lane={lane}&isEnabled={isEnabled.ToString().ToLowerInvariant()}";
        return PostNoContentAsync(url);
    }

    public Task RequestLaneFrequency(Guid id, byte lane, byte? bandId, int frequencyInMHz)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"/api/immersionrc/request-frequency?id={id}&lane={lane}&frequencyInMHz={frequencyInMHz}");
        if (bandId.HasValue) sb.Append($"&bandId={bandId.Value}");
        return PostNoContentAsync(sb.ToString());
    }

    public Task RequestLaneThreshold(Guid id, byte lane, float threshold)
    {
        var url = $"/api/immersionrc/request-threshold?id={id}&lane={lane}&threshold={threshold.ToString(CultureInfo.InvariantCulture)}";
        return PostNoContentAsync(url);
    }

    public Task RequestLaneGain(Guid id, byte lane, ushort gain)
    {
        var url = $"/api/immersionrc/request-gain?id={id}&lane={lane}&gain={gain}";
        return PostNoContentAsync(url);
    }

    public Task MarkAsConnected(Guid id)
    {
        var url = $"/api/immersionrc/mark-connected?id={id}";
        return PostNoContentAsync(url);
    }

    public Task MarkAsDisconnected(Guid id)
    {
        var url = $"/api/immersionrc/mark-disconnected?id={id}";
        return PostNoContentAsync(url);
    }
}
