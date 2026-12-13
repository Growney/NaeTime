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

    public Task AddPilot(Guid sessionId, Guid pilotId) => PostOrThrowReasonAsync($"/api/openpractice/add-pilot?sessionId={sessionId}&pilotId={pilotId}");

    public Task RemovePilot(Guid sessionId, Guid pilotId) => PostOrThrowReasonAsync($"/api/openpractice/remove-pilot?sessionId={sessionId}&pilotId={pilotId}");

    /// <exception cref="InvalidOperationException">The server refused it; the message says why.</exception>
    private async Task PostOrThrowReasonAsync(string url)
    {
        using HttpResponseMessage res = await _http.PostAsync(url, null).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode)
        {
            string reason = (await res.Content.ReadAsStringAsync().ConfigureAwait(false)).Trim().Trim('"');
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(reason) ? $"The server refused it ({(int)res.StatusCode})" : reason);
        }
    }

    public Task MarkEndOfPilotPack(Guid sessionId, Guid pilotId, Guid packEndId, DateTime utcTime)
    {
        var url = $"/api/openpractice/mark-end-of-pilot-pack?sessionId={sessionId}&pilotId={pilotId}&packEndId={packEndId}&utcTime={Uri.EscapeDataString(utcTime.ToUniversalTime().ToString("o"))}";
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

    private record StartRaceRequest(Guid SessionId, Guid RaceId, IReadOnlyList<OpenPracticeRaceLaneSetup> Lanes, uint LapCount, double CountdownInMs);
    private record ProblemDetailsDto(string? Title, string? Detail);

    public async Task StartRace(Guid sessionId, Guid raceId, IEnumerable<OpenPracticeRaceLaneSetup> lanes, uint lapCount, TimeSpan countdown)
    {
        StartRaceRequest request = new(sessionId, raceId, lanes.ToList(), lapCount, countdown.TotalMilliseconds);
        using var res = await _http.PostAsJsonAsync("/api/openpractice/start-race", request).ConfigureAwait(false);
        if (res.StatusCode == System.Net.HttpStatusCode.BadRequest)
        {
            // Surface why the race was refused (e.g. one already running) rather than a bare status code.
            ProblemDetailsDto? problem = await res.Content.ReadFromJsonAsync<ProblemDetailsDto>().ConfigureAwait(false);
            throw new InvalidOperationException(problem?.Detail ?? problem?.Title ?? "The race could not be started.");
        }
        res.EnsureSuccessStatusCode();
    }

    public Task FinishRace(Guid sessionId, Guid raceId)
        => PostNoContentAsync($"/api/openpractice/finish-race?sessionId={sessionId}&raceId={raceId}");

    public async Task AddRacePass(Guid sessionId, Guid raceId, Guid pilotId, Guid detectionId, TimeSpan raceTime)
    {
        string url = $"/api/openpractice/add-race-pass?sessionId={sessionId}&raceId={raceId}&pilotId={pilotId}&detectionId={detectionId}&raceTimeInMs={raceTime.TotalMilliseconds.ToString(CultureInfo.InvariantCulture)}";
        using var res = await _http.PostAsync(url, null).ConfigureAwait(false);
        if (res.StatusCode == System.Net.HttpStatusCode.BadRequest)
        {
            ProblemDetailsDto? problem = await res.Content.ReadFromJsonAsync<ProblemDetailsDto>().ConfigureAwait(false);
            throw new InvalidOperationException(problem?.Detail ?? problem?.Title ?? "The pass could not be added.");
        }
        res.EnsureSuccessStatusCode();
    }

    public async Task AddLaneDetection(Guid sessionId, byte lane, Guid timerId, Guid pilotId, Guid detectionId, DateTime utcTime, ulong? hardwareTime = null, uint? clockEpoch = null)
    {
        long utcTimeMs = new DateTimeOffset(DateTime.SpecifyKind(utcTime.Kind == DateTimeKind.Local ? utcTime.ToUniversalTime() : utcTime, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
        string url = $"/api/openpractice/add-lane-detection?sessionId={sessionId}&lane={lane}&timerId={timerId}&pilotId={pilotId}&detectionId={detectionId}&utcTimeMs={utcTimeMs}{HardwareTimeQuery(hardwareTime, clockEpoch)}";
        using var res = await _http.PostAsync(url, null).ConfigureAwait(false);
        if (res.StatusCode == System.Net.HttpStatusCode.BadRequest)
        {
            ProblemDetailsDto? problem = await res.Content.ReadFromJsonAsync<ProblemDetailsDto>().ConfigureAwait(false);
            throw new InvalidOperationException(problem?.Detail ?? problem?.Title ?? "The detection could not be added.");
        }
        res.EnsureSuccessStatusCode();
    }

    private static string HardwareTimeQuery(ulong? hardwareTime, uint? clockEpoch)
        => (hardwareTime.HasValue ? $"&hardwareTime={hardwareTime.Value}" : string.Empty) + (hardwareTime.HasValue && clockEpoch.HasValue ? $"&clockEpoch={clockEpoch.Value}" : string.Empty);

    public async Task AddRaceLaneDetection(Guid sessionId, Guid raceId, byte lane, Guid timerId, Guid detectionId, DateTime utcTime, ulong? hardwareTime = null, uint? clockEpoch = null)
    {
        long utcTimeMs = new DateTimeOffset(DateTime.SpecifyKind(utcTime.Kind == DateTimeKind.Local ? utcTime.ToUniversalTime() : utcTime, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
        string url = $"/api/openpractice/add-race-lane-detection?sessionId={sessionId}&raceId={raceId}&lane={lane}&timerId={timerId}&detectionId={detectionId}&utcTimeMs={utcTimeMs}{HardwareTimeQuery(hardwareTime, clockEpoch)}";
        using var res = await _http.PostAsync(url, null).ConfigureAwait(false);
        if (res.StatusCode == System.Net.HttpStatusCode.BadRequest)
        {
            ProblemDetailsDto? problem = await res.Content.ReadFromJsonAsync<ProblemDetailsDto>().ConfigureAwait(false);
            throw new InvalidOperationException(problem?.Detail ?? problem?.Title ?? "The detection could not be added.");
        }
        res.EnsureSuccessStatusCode();
    }

    public Task CancelRace(Guid sessionId, Guid raceId)
        => PostNoContentAsync($"/api/openpractice/cancel-race?sessionId={sessionId}&raceId={raceId}");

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
