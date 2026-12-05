using System.Globalization;
using System.Net.Http.Json;
using NaeTime.Command.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Client.Clients;

public class OpenPracticeCommandClient : IOpenPracticeCommandHandler
{
    private readonly HttpClient _http;

    public OpenPracticeCommandClient(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    private async Task PostNoContentAsync(string url)
    {
        using var res = await _http.PostAsync(url, null).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();
    }

    public Task ScheduleSession(Guid id, Guid trackId, string name, TimeSpan? minimumLapTime, TimeSpan? maximumLapTime)
    {
        var url = $"/api/openpractice/schedule?id={id}&trackId={trackId}&name={Uri.EscapeDataString(name)}";
        if(minimumLapTime.HasValue)
            url += $"&minimumLapTimeInMs={minimumLapTime.Value.TotalMilliseconds.ToString(CultureInfo.InvariantCulture)}";
        if(maximumLapTime.HasValue)
            url += $"&maximumLapTimeInMs={maximumLapTime.Value.TotalMilliseconds.ToString(CultureInfo.InvariantCulture)}";

        return PostNoContentAsync(url);
    }

    public Task CloneSession(Guid newId, Guid existingId, string newName)
    {
        var url = $"/api/openpractice/clone?newId={newId}&existingId={existingId}&newName={Uri.EscapeDataString(newName)}";
        return PostNoContentAsync(url);
    }

    public Task CloneSessionOnNewTrack(Guid newId, Guid existingId, string newName, Guid trackId)
    {
        var url = $"/api/openpractice/clone-newtrack?newId={newId}&existingId={existingId}&newName={Uri.EscapeDataString(newName)}&trackId={trackId}";
        return PostNoContentAsync(url);
    }

    public Task RenameSession(Guid sessionId, string name)
    {
        var url = $"/api/openpractice/rename?sessionId={sessionId}&name={Uri.EscapeDataString(name)}";
        return PostNoContentAsync(url);
    }

    public Task DisableLane(Guid sessionId, byte lane)
    {
        var url = $"/api/openpractice/disable-lane?sessionId={sessionId}&lane={lane}";
        return PostNoContentAsync(url);
    }

    public Task EnableLane(Guid sessionId, byte lane)
    {
        var url = $"/api/openpractice/enable-lane?sessionId={sessionId}&lane={lane}";
        return PostNoContentAsync(url);
    }

    public Task TuneLane(Guid sessionId, byte lane, byte? bandId, int frequencyInMhz)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"/api/openpractice/tune-lane?sessionId={sessionId}&lane={lane}&frequencyInMhz={frequencyInMhz}");
        if (bandId.HasValue) sb.Append($"&bandId={bandId.Value}");
        return PostNoContentAsync(sb.ToString());
    }

    public Task SetLanePilot(Guid sessionId, byte lane, Guid pilotId)
    {
        var url = $"/api/openpractice/set-lane-pilot?sessionId={sessionId}&lane={lane}&pilotId={pilotId}";
        return PostNoContentAsync(url);
    }

    public Task ResetLanePilot(Guid sessionId, byte lane)
    {
        var url = $"/api/openpractice/reset-lane-pilot?sessionId={sessionId}&lane={lane}";
        return PostNoContentAsync(url);
    }

    public Task SwapLanePilot(Guid sessionId, byte fromLane, byte toLane)
    {
        var url = $"/api/openpractice/swap-lane-pilot?sessionId={sessionId}&fromLane={fromLane}&toLane={toLane}";
        return PostNoContentAsync(url);
    }

    public Task MarkEndOfPilotPack(Guid sessionId, Guid pilotId, Guid packEndId, long softwareTime, DateTime utcTime)
    {
        var url = $"/api/openpractice/mark-end-of-pilot-pack?sessionId={sessionId}&pilotId={pilotId}&packEndId={packEndId}&softwareTime={softwareTime}&utcTime={Uri.EscapeDataString(utcTime.ToUniversalTime().ToString("o"))}";
        return PostNoContentAsync(url);
    }

    public Task MarkEndOfPilotPackNow(Guid sessionId, Guid pilotId, Guid packEndId)
    {
        var url = $"/api/openpractice/mark-end-of-pilot-pack-now?sessionId={sessionId}&pilotId={pilotId}&packEndId={packEndId}";
        return PostNoContentAsync(url);
    }

    public Task RemoveEndOfPilotPack(Guid sessionId, Guid pilotId, Guid packEndId)
    {
        var url = $"/api/openpractice/remove-end-of-pilot-pack?sessionId={sessionId}&pilotId={pilotId}&packEndId={packEndId}";
        return PostNoContentAsync(url);
    }

    public Task SetMinimumLapTime(Guid sessionId, TimeSpan minimumLapTime)
    {
        var url = $"/api/openpractice/set-minimum-lap-time?sessionId={sessionId}&minimumLapTimeInMs={minimumLapTime.TotalMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        return PostNoContentAsync(url);
    }

    public Task ResetMinimumLapTime(Guid sessionId)
    {
        var url = $"/api/openpractice/reset-minimum-lap-time?sessionId={sessionId}";
        return PostNoContentAsync(url);
    }

    public Task SetMaximumLapTime(Guid sessionId, TimeSpan maximumLapTime)
    {
        var url = $"/api/openpractice/set-maximum-lap-time?sessionId={sessionId}&maximumLapTimeInMs={maximumLapTime.TotalMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        return PostNoContentAsync(url);
    }

    public Task ResetMaximumLapTime(Guid sessionId)
    {
        var url = $"/api/openpractice/reset-maximum-lap-time?sessionId={sessionId}";
        return PostNoContentAsync(url);
    }

    public Task SetPilotMinimumLapTime(Guid sessionId, Guid pilotId, TimeSpan minimumLapTime)
    {
        var url = $"/api/openpractice/set-pilot-minimum-lap-time?sessionId={sessionId}&pilotId={pilotId}&minimumLapTimeInMs={minimumLapTime.TotalMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        return PostNoContentAsync(url);
    }

    public Task ResetPilotMinimumLapTime(Guid sessionId, Guid pilotId)
    {
        var url = $"/api/openpractice/reset-pilot-minimum-lap-time?sessionId={sessionId}&pilotId={pilotId}";
        return PostNoContentAsync(url);
    }

    public Task SetPilotMaximumLapTime(Guid sessionId, Guid pilotId, TimeSpan maximumLapTime)
    {
        var url = $"/api/openpractice/set-pilot-maximum-lap-time?sessionId={sessionId}&pilotId={pilotId}&maximumLapTimeInMs={maximumLapTime.TotalMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        return PostNoContentAsync(url);
    }

    public Task ResetPilotMaximumLapTime(Guid sessionId, Guid pilotId)
    {
        var url = $"/api/openpractice/reset-pilot-maximum-lap-time?sessionId={sessionId}&pilotId={pilotId}";
        return PostNoContentAsync(url);
    }
}
