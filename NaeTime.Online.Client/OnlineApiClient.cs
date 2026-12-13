using Microsoft.Extensions.Options;
using NaeTime.Online.Abstractions;
using NaeTime.Online.Abstractions.Api;
using NaeTime.Online.Client.Authentication;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace NaeTime.Online.Client;

/// <summary>Calls the NaeTime Online API as the signed in user.</summary>
public class OnlineApiClient
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly OnlineAuthenticationService _authentication;
    private readonly NaeTimeOnlineOptions _options;

    public OnlineApiClient(IHttpClientFactory httpClientFactory, OnlineAuthenticationService authentication, IOptions<NaeTimeOnlineOptions> options)
    {
        _httpClientFactory = httpClientFactory;
        _authentication = authentication;
        _options = options.Value;
    }

    public Task<List<OnlineClub>> GetClubs(CancellationToken cancellationToken = default)
        => Get<List<OnlineClub>>(OnlineApiRoutes.Clubs, cancellationToken);

    public Task<List<OnlineScheduledSession>> GetSessions(CancellationToken cancellationToken = default)
        => Get<List<OnlineScheduledSession>>(OnlineApiRoutes.Sessions, cancellationToken);

    /// <summary>Creates a club session for a session on this device, timed by this device.</summary>
    public Task<SessionTimingResponse> PublishSession(Guid clubId, PublishSessionRequest request, CancellationToken cancellationToken = default)
        => PostForTiming(OnlineApiRoutes.PublishSession(clubId), request, cancellationToken);

    /// <summary>Starts timing a club session on this device.</summary>
    public Task<SessionTimingResponse> StartSession(Guid onlineSessionId, StartSessionRequest request, CancellationToken cancellationToken = default)
        => PostForTiming(OnlineApiRoutes.StartSession(onlineSessionId), request, cancellationToken);

    /// <summary>The pilots signed up for a session in one of the user's clubs.</summary>
    public Task<List<OnlineSessionPilot>> GetSessionPilots(Guid onlineSessionId, CancellationToken cancellationToken = default)
        => Get<List<OnlineSessionPilot>>(OnlineApiRoutes.SessionPilots(onlineSessionId), cancellationToken);

    /// <summary>The NaeTime Online pilots with any of the (normalised) email addresses.</summary>
    public async Task<List<OnlinePilotMatch>> ResolvePilots(IReadOnlyList<string> emails, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await Send(HttpMethod.Post, OnlineApiRoutes.ResolvePilots, new ResolvePilotsRequest(emails), cancellationToken).ConfigureAwait(false);
        await EnsureSuccess(response).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<List<OnlinePilotMatch>>(cancellationToken).ConfigureAwait(false) ?? [];
    }

    /// <summary>The link's sync state; null when the link no longer exists online.</summary>
    public async Task<LinkSyncState?> GetSyncState(Guid linkId, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await Send(HttpMethod.Get, OnlineApiRoutes.SyncState(linkId), null, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            return null;
        }
        await EnsureSuccess(response).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<LinkSyncState>(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Uploads a batch of the link's integration events, which NaeTime Online applies once each, in order.</summary>
    /// <exception cref="OnlineSyncOutOfStepException">
    /// The events don't follow on from what NaeTime Online has, so the link needs starting again with a new snapshot.
    /// </exception>
    public Task PostEvents(Guid linkId, SyncedEventBatch batch, CancellationToken cancellationToken = default)
        => Upload(HttpMethod.Post, OnlineApiRoutes.Events(linkId), batch, cancellationToken);

    private async Task<T> Get<T>(string path, CancellationToken cancellationToken) where T : new()
    {
        using HttpResponseMessage response = await Send(HttpMethod.Get, path, null, cancellationToken).ConfigureAwait(false);
        await EnsureSuccess(response).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken).ConfigureAwait(false) ?? new T();
    }

    private async Task<SessionTimingResponse> PostForTiming(string path, object request, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await Send(HttpMethod.Post, path, request, cancellationToken).ConfigureAwait(false);
        await EnsureSuccess(response).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<SessionTimingResponse>(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("NaeTime Online didn't say which session this device is timing.");
    }

    /// <summary>Uploads to a link, compressed as a batch of events can be large when a link is started.</summary>
    private async Task Upload<T>(HttpMethod method, string path, T body, CancellationToken cancellationToken)
    {
        using MemoryStream compressed = new();
        await using (GZipStream gzip = new(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            await JsonSerializer.SerializeAsync(gzip, body, JsonSerializerOptions.Web, cancellationToken).ConfigureAwait(false);
        }
        ByteArrayContent content = new(compressed.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        content.Headers.ContentEncoding.Add("gzip");

        using HttpResponseMessage response = await Send(method, path, content, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            throw new OnlineLinkRemovedException();
        }
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            throw new OnlineSyncOutOfStepException(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        }
        await EnsureSuccess(response).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        string accessToken = await _authentication.GetAccessToken(cancellationToken).ConfigureAwait(false) ?? throw new OnlineNotConnectedException();

        HttpClient http = _httpClientFactory.CreateClient(OnlineAuthenticationService.HttpClientName);
        using HttpRequestMessage request = new(method, _options.GetUrl(path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (body is HttpContent content)
        {
            request.Content = content;
        }
        else if (body != null)
        {
            request.Content = JsonContent.Create(body, body.GetType());
        }

        HttpResponseMessage response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            response.Dispose();
            _authentication.AccessTokenRejected();
            throw new OnlineNotConnectedException();
        }
        return response;
    }

    private static async Task EnsureSuccess(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }
        string detail = (await response.Content.ReadAsStringAsync().ConfigureAwait(false)).Trim().Trim('"');
        bool hasDetail = !string.IsNullOrWhiteSpace(detail) && detail.Length <= 300;
        string message = response.StatusCode switch
        {
            HttpStatusCode.Forbidden => "You're not an organiser of that club in NaeTime Online.",
            HttpStatusCode.NotFound => "That club or session no longer exists in NaeTime Online.",
            // NaeTime Online says why it refused, such as another device timing the session.
            HttpStatusCode.Conflict or HttpStatusCode.BadRequest when hasDetail => detail,
            _ => $"NaeTime Online returned {(int)response.StatusCode} {response.ReasonPhrase}.{(hasDetail ? $" {detail}" : null)}",
        };
        throw new HttpRequestException(message, null, response.StatusCode);
    }
}
