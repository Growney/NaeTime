using System.Globalization;
using System.Net.Http.Json;
using NaeTime.Command.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Client.Clients;

public class NaeTimeNodeCommandClient : INaeTimeNodeCommandHandler
{
    private readonly HttpClient _http;

    public NaeTimeNodeCommandClient(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    private async Task PostNoContentAsync(string url)
    {
        using var res = await _http.PostAsync(url, null).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();
    }

    public Task RegisterSerialEsp32Node(Guid id, string name, string port, byte lanes)
    {
        var url = $"/api/node/configure-serial-esp32?id={id}&name={Uri.EscapeDataString(name)}&port={Uri.EscapeDataString(port)}&lanes={lanes}";
        return PostNoContentAsync(url);
    }

    public Task ChangeSerialEsp32Configuration(Guid id, string port)
    {
        var url = $"/api/node/reconfigure-serial?id={id}&port={Uri.EscapeDataString(port)}";
        return PostNoContentAsync(url);
    }

    public Task RenameDevice(Guid id, string name)
    {
        var url = $"/api/node/rename?id={id}&name={Uri.EscapeDataString(name)}";
        return PostNoContentAsync(url);
    }

    public Task RequestLaneStatus(Guid id, byte lane, bool isEnabled)
    {
        var endpoint = isEnabled ? "/api/node/request-enable-lane" : "/api/node/request-disable-lane";
        var url = $"{endpoint}?id={id}&lane={lane}";
        return PostNoContentAsync(url);
    }

    public Task ConfirmLaneStatus(Guid id, byte lane, bool isEnabled)
    {
        var endpoint = isEnabled ? "/api/node/confirm-enabled" : "/api/node/confirm-disabled";
        var url = $"{endpoint}?id={id}&lane={lane}";
        return PostNoContentAsync(url);
    }

    public Task RequestLaneFrequency(Guid id, byte lane, byte? bandId, int frequencyInMHz)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"/api/node/request-frequency?id={id}&lane={lane}&frequencyInMHz={frequencyInMHz}");
        if (bandId.HasValue) sb.Append($"&bandId={bandId.Value}");
        return PostNoContentAsync(sb.ToString());
    }

    public Task ConfirmLaneFrequencyTuned(Guid id, byte lane, byte? bandId, int frequencyInMHz)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"/api/node/confirm-frequency?id={id}&lane={lane}&frequencyInMHz={frequencyInMHz}");
        if (bandId.HasValue) sb.Append($"&bandId={bandId.Value}");
        return PostNoContentAsync(sb.ToString());
    }

    public Task RequestLanePassColour(Guid id, byte lane, uint colour)
    {
        var url = $"/api/node/request-pass-colour?id={id}&lane={lane}&colour={colour}";
        return PostNoContentAsync(url);
    }

    public Task ConfirmLanePassColour(Guid id, byte lane, uint colour)
    {
        var url = $"/api/node/confirm-pass-colour?id={id}&lane={lane}&colour={colour}";
        return PostNoContentAsync(url);
    }

    public Task FailLanePassColourConfiguration(Guid id, byte lane, uint colour, string reason)
    {
        var url = $"/api/node/fail-pass-colour?id={id}&lane={lane}&colour={colour}&reason={Uri.EscapeDataString(reason)}";
        return PostNoContentAsync(url);
    }

    public Task RequestLaneEntryThreshold(Guid id, byte lane, ushort threshold)
    {
        var url = $"/api/node/request-entry-threshold?id={id}&lane={lane}&threshold={threshold}";
        return PostNoContentAsync(url);
    }

    public Task ConfirmLaneEntryThreshold(Guid id, byte lane, ushort threshold)
    {
        var url = $"/api/node/confirm-entry-threshold?id={id}&lane={lane}&threshold={threshold}";
        return PostNoContentAsync(url);
    }

    public Task RequestLaneExitThreshold(Guid id, byte lane, ushort threshold)
    {
        var url = $"/api/node/request-exit-threshold?id={id}&lane={lane}&threshold={threshold}";
        return PostNoContentAsync(url);
    }

    public Task ConfirmLaneExitThreshold(Guid id, byte lane, ushort threshold)
    {
        var url = $"/api/node/confirm-exit-threshold?id={id}&lane={lane}&threshold={threshold}";
        return PostNoContentAsync(url);
    }

    public Task RegisterNetworkNode(Guid id, string name, string host, ushort port, byte lanes)
    {
        var url = $"/api/node/register-network?id={id}&name={Uri.EscapeDataString(name)}&host={Uri.EscapeDataString(host)}&port={port}&lanes={lanes}";
        return PostNoContentAsync(url);
    }

    public Task ReconfigureNetworkDevice(Guid id, string host, ushort port)
    {
        var url = $"/api/node/reconfigure-network?id={id}&host={Uri.EscapeDataString(host)}&port={port}";
        return PostNoContentAsync(url);
    }

    public Task FailLaneStatusConfiguration(Guid id, byte lane, bool desiredStatus, string reason)
    {
        var url = $"/api/node/fail-lane-status?id={id}&lane={lane}&desiredStatus={desiredStatus.ToString().ToLowerInvariant()}&reason={Uri.EscapeDataString(reason)}";
        return PostNoContentAsync(url);
    }

    public Task FailLaneFrequencyTuning(Guid id, byte lane, byte? bandId, int frequencyInMHz, string reason)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"/api/node/fail-frequency?id={id}&lane={lane}&frequencyInMHz={frequencyInMHz}&reason={Uri.EscapeDataString(reason)}");
        if (bandId.HasValue) sb.Append($"&bandId={bandId.Value}");
        return PostNoContentAsync(sb.ToString());
    }

    public Task FailLaneEntryThresholdConfiguration(Guid id, byte lane, ushort threshold, string reason)
    {
        var url = $"/api/node/fail-entry-threshold?id={id}&lane={lane}&threshold={threshold}&reason={Uri.EscapeDataString(reason)}";
        return PostNoContentAsync(url);
    }

    public Task FailLaneExitThresholdConfiguration(Guid id, byte lane, ushort threshold, string reason)
    {
        var url = $"/api/node/fail-exit-threshold?id={id}&lane={lane}&threshold={threshold}&reason={Uri.EscapeDataString(reason)}";
        return PostNoContentAsync(url);
    }

    private static string DetectionQuery(NodeDetectionSettings s)
        => $"isAutomatic={s.IsAutomatic.ToString().ToLowerInvariant()}&entryPercent={s.EntryPercent}&exitPercent={s.ExitPercent}&acceptPercent={s.AcceptPercent}&timingPercent={s.TimingPercent}"
           + $"&minimumPeakHeight={s.MinimumPeakHeight}&poweredMargin={s.PoweredMargin}&flyingMovement={s.FlyingMovement}&mergeMilliseconds={s.MergeMilliseconds}";

    public Task RequestLaneDetection(Guid id, byte lane, NodeDetectionSettings settings)
        => PostNoContentAsync($"/api/node/request-lane-detection?id={id}&lane={lane}&{DetectionQuery(settings)}");

    public Task ConfirmLaneDetection(Guid id, byte lane, NodeDetectionSettings settings)
        => PostNoContentAsync($"/api/node/confirm-lane-detection?id={id}&lane={lane}&{DetectionQuery(settings)}");

    public Task FailLaneDetectionConfiguration(Guid id, byte lane, NodeDetectionSettings settings, string reason)
        => PostNoContentAsync($"/api/node/fail-lane-detection?id={id}&lane={lane}&{DetectionQuery(settings)}&reason={Uri.EscapeDataString(reason)}");

    public Task RequestLaneDetectionReset(Guid id, byte lane)
        => PostNoContentAsync($"/api/node/reset-lane-detection?id={id}&lane={lane}");

    public Task RequestAdcAttenuation(Guid id, byte attenuation)
    {
        var url = $"/api/node/request-adc-attenuation?id={id}&attenuation={attenuation}";
        return PostNoContentAsync(url);
    }

    public Task ConfirmAdcAttenuation(Guid id, byte attenuation)
    {
        var url = $"/api/node/confirm-adc-attenuation?id={id}&attenuation={attenuation}";
        return PostNoContentAsync(url);
    }

    public Task FailAdcAttenuationConfiguration(Guid id, byte attenuation, string reason)
    {
        var url = $"/api/node/fail-adc-attenuation?id={id}&attenuation={attenuation}&reason={Uri.EscapeDataString(reason)}";
        return PostNoContentAsync(url);
    }

    public Task ConfirmLaneCount(Guid id, byte lanes)
    {
        var url = $"/api/node/confirm-lane-count?id={id}&lanes={lanes}";
        return PostNoContentAsync(url);
    }

    public Task MarkAsConnected(Guid id)
    {
        var url = $"/api/node/mark-connected?id={id}";
        return PostNoContentAsync(url);
    }

    public Task MarkAsDisconnected(Guid id)
    {
        var url = $"/api/node/mark-disconnected?id={id}";
        return PostNoContentAsync(url);
    }

    public Task SetupLaneForSession(Guid id, byte lane, bool isEnabled, byte? bandId, int frequencyInMHz)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"/api/node/setup-lane-for-session?id={id}&lane={lane}&isEnabled={isEnabled.ToString(CultureInfo.InvariantCulture)}&frequencyInMHz={frequencyInMHz}");
        if (bandId.HasValue) sb.Append($"&bandId={bandId.Value}");
        return PostNoContentAsync(sb.ToString());
    }

    public Task ConfirmLaneSetup(Guid timerId, byte laneId, bool isEnabled, byte? bandId, int frequencyInMHz, ushort entryThreshold, ushort exitThreshold)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"/api/node/confirm-lane-setup?timerId={timerId}&laneId={laneId}&isEnabled={isEnabled.ToString(CultureInfo.InvariantCulture)}&frequencyInMHz={frequencyInMHz}&entryThreshold={entryThreshold}&exitThreshold={exitThreshold}");
        if (bandId.HasValue) sb.Append($"&bandId={bandId.Value}");
        return PostNoContentAsync(sb.ToString());
    }
}
