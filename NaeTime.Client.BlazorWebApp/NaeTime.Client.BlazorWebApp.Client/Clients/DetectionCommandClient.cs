using NaeTime.Command.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Client.Clients;

public class DetectionCommandClient : IDetectionCommandHandler
{
    private readonly HttpClient _http;

    public DetectionCommandClient(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    private async Task PostNoContentAsync(string url)
    {
        using var res = await _http.PostAsync(url, null).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();
    }

    public Task Trigger(Guid id, Guid timerId, byte laneId, ulong hardwareTime, uint? clockEpoch, DateTime utcTime, TimeSpan? timeUncertainty)
    {
        var url = $"/api/detection/trigger?id={id}&timerId={timerId}&laneId={laneId}&hardwareTime={hardwareTime}{(clockEpoch.HasValue ? $"&clockEpoch={clockEpoch.Value}" : string.Empty)}&utcTime={Uri.EscapeDataString(utcTime.ToUniversalTime().ToString("O"))}{(timeUncertainty.HasValue ? $"&timeUncertaintyTicks={timeUncertainty.Value.Ticks}" : string.Empty)}";
        return PostNoContentAsync(url);
    }

    public Task Trigger(Guid id, Guid timerId, byte laneId)
    {
        var url = $"/api/detection/trigger-minimal?id={id}&timerId={timerId}&laneId={laneId}";
        return PostNoContentAsync(url);
    }

    public Task OverrideSession(Guid detectionId, Guid sessionId)
    {
        var url = $"/api/detection/override-session?detectionId={detectionId}&sessionId={sessionId}";
        return PostNoContentAsync(url);
    }

    public Task OverridePilot(Guid detectionId, Guid pilotId)
    {
        var url = $"/api/detection/override-pilot?detectionId={detectionId}&pilotId={pilotId}";
        return PostNoContentAsync(url);
    }

    public Task SetStatus(Guid detectionId, bool isValid)
    {
        var url = $"/api/detection/set-status?detectionId={detectionId}&isValid={isValid}";
        return PostNoContentAsync(url);
    }

    public Task Move(Guid detectionId, DateTime utcTime)
    {
        var url = $"/api/detection/move?detectionId={detectionId}&utcTime={Uri.EscapeDataString(utcTime.ToUniversalTime().ToString("O"))}";
        return PostNoContentAsync(url);
    }
}
