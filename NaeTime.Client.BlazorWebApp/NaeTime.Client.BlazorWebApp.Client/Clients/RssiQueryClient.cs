using System.Net.Http.Json;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Clients;

public class RssiQueryClient : IRssiQueryHandler
{
    private readonly HttpClient _http;

    public RssiQueryClient(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    public async Task<RssiStorage> GetRssiStorage()
        => await _http.GetFromJsonAsync<RssiStorage>("/api/rssi/storage").ConfigureAwait(false)
            ?? throw new InvalidOperationException("The server returned no RSSI storage details.");

    public async Task<IReadOnlyList<RaceRssiSummary>> GetSessionRaceRssi(Guid sessionId)
        => await _http.GetFromJsonAsync<List<RaceRssiSummary>>($"/api/rssi/session/{sessionId}/races").ConfigureAwait(false) ?? [];

    public async Task<IReadOnlyList<RssiValue>> GetRaceRssi(Guid raceId, byte? lane = null)
        => await _http.GetFromJsonAsync<List<RssiValue>>($"/api/rssi/race/{raceId}{LaneQuery(lane)}").ConfigureAwait(false) ?? [];

    public async Task<IReadOnlyList<RssiPeriod>> GetSessionLaneRssiPeriods(Guid sessionId, byte lane)
        => await _http.GetFromJsonAsync<List<RssiPeriod>>($"/api/rssi/session/{sessionId}/lane/{lane}/periods").ConfigureAwait(false) ?? [];

    public async Task<IReadOnlyList<RssiValue>> GetSessionLaneRssi(Guid sessionId, byte lane, DateTime fromUtcTime, DateTime toUtcTime)
        => await _http.GetFromJsonAsync<List<RssiValue>>($"/api/rssi/session/{sessionId}/lane/{lane}?fromMs={ToUnixMs(fromUtcTime)}&toMs={ToUnixMs(toUtcTime)}").ConfigureAwait(false) ?? [];

    public async Task<LaneDetectionHistory> GetSessionLaneDetection(Guid sessionId, byte lane, DateTime fromUtcTime, DateTime toUtcTime)
        => await _http.GetFromJsonAsync<LaneDetectionHistory>($"/api/rssi/session/{sessionId}/lane/{lane}/detection?fromMs={ToUnixMs(fromUtcTime)}&toMs={ToUnixMs(toUtcTime)}").ConfigureAwait(false) ?? LaneDetectionHistory.Empty;

    private static long ToUnixMs(DateTime utcTime)
        => new DateTimeOffset(DateTime.SpecifyKind(utcTime.Kind == DateTimeKind.Local ? utcTime.ToUniversalTime() : utcTime, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

    private static string LaneQuery(byte? lane) => lane.HasValue ? $"?lane={lane.Value}" : string.Empty;
}
