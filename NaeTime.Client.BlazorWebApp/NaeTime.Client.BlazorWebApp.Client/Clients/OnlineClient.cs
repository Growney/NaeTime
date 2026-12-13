using NaeTime.Online.Abstractions;
using System.Net;
using System.Net.Http.Json;

namespace NaeTime.Client.BlazorWebApp.Client.Clients;

/// <summary>Talks to the device's server, which does the talking to NaeTime Online.</summary>
public class OnlineClient : IOnlineQueryHandler, IOnlineCommandHandler
{
    private readonly HttpClient _http;

    public OnlineClient(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    /// <exception cref="InvalidOperationException">The server refused; the message says why.</exception>
    private static async Task EnsureSuccess(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }
        string reason = (await response.Content.ReadAsStringAsync().ConfigureAwait(false)).Trim().Trim('"');
        throw new InvalidOperationException(string.IsNullOrWhiteSpace(reason) ? $"The server refused it ({(int)response.StatusCode})" : reason);
    }

    private async Task<T> GetAsync<T>(string url)
    {
        using HttpResponseMessage response = await _http.GetAsync(url).ConfigureAwait(false);
        await EnsureSuccess(response).ConfigureAwait(false);
        return (await response.Content.ReadFromJsonAsync<T>().ConfigureAwait(false))!;
    }

    private async Task PostAsync(string url, object? body = null)
    {
        using HttpResponseMessage response = body == null ? await _http.PostAsync(url, null).ConfigureAwait(false) : await _http.PostAsJsonAsync(url, body).ConfigureAwait(false);
        await EnsureSuccess(response).ConfigureAwait(false);
    }

    public Task<OnlineAccountStatus> GetAccountStatus() => GetAsync<OnlineAccountStatus>("/api/online/account");

    public async Task<IReadOnlyList<OnlineClub>> GetClubs() => await GetAsync<List<OnlineClub>>("/api/online/clubs").ConfigureAwait(false);

    public async Task<IReadOnlyList<OnlineClubSession>> GetOnlineSessions() => await GetAsync<List<OnlineClubSession>>("/api/online/sessions").ConfigureAwait(false);

    public async Task<IReadOnlyList<OnlineSessionLinkDetails>> GetSessionLinks() => await GetAsync<List<OnlineSessionLinkDetails>>("/api/online/links").ConfigureAwait(false);

    public async Task<OnlineSessionLinkDetails?> GetSessionLink(Guid sessionId)
    {
        using HttpResponseMessage response = await _http.GetAsync($"/api/online/links/{sessionId}").ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
        await EnsureSuccess(response).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<OnlineSessionLinkDetails>().ConfigureAwait(false);
    }

    public async Task<OnlineAccountStatus> Connect()
    {
        using HttpResponseMessage response = await _http.PostAsync("/api/online/connect", null).ConfigureAwait(false);
        await EnsureSuccess(response).ConfigureAwait(false);
        return (await response.Content.ReadFromJsonAsync<OnlineAccountStatus>().ConfigureAwait(false))!;
    }

    public Task Disconnect() => PostAsync("/api/online/disconnect");

    public Task PublishSession(Guid sessionId, Guid clubId) => PostAsync($"/api/online/links/{sessionId}", new { ClubId = clubId });

    public Task StartOnlineSession(Guid onlineSessionId, Guid trackId) => PostAsync($"/api/online/sessions/{onlineSessionId}/start", new { TrackId = trackId });

    public async Task StopSyncing(Guid sessionId)
    {
        using HttpResponseMessage response = await _http.DeleteAsync($"/api/online/links/{sessionId}").ConfigureAwait(false);
        await EnsureSuccess(response).ConfigureAwait(false);
    }

    public Task SyncSession(Guid sessionId) => PostAsync($"/api/online/links/{sessionId}/sync");

    public async Task<OnlinePilotImport> ImportSignedUpPilots(Guid sessionId)
    {
        using HttpResponseMessage response = await _http.PostAsync($"/api/online/links/{sessionId}/pilots", null).ConfigureAwait(false);
        await EnsureSuccess(response).ConfigureAwait(false);
        return (await response.Content.ReadFromJsonAsync<OnlinePilotImport>().ConfigureAwait(false))!;
    }
}
