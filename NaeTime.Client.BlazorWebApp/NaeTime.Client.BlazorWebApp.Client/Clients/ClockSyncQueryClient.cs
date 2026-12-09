using System.Net.Http.Json;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Clients;

public class ClockSyncQueryClient : IClockSyncQueryHandler
{
    private readonly HttpClient _http;

    public ClockSyncQueryClient(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    public async Task<IReadOnlyList<TimerClockSync>> GetTimerClockSync()
        => await _http.GetFromJsonAsync<List<TimerClockSync>>("/api/hardware/clock-sync").ConfigureAwait(false) ?? [];

    public async Task<IReadOnlyList<ClockSyncPass>> GetRecentPasses()
        => await _http.GetFromJsonAsync<List<ClockSyncPass>>("/api/hardware/clock-sync/passes").ConfigureAwait(false) ?? [];
}
