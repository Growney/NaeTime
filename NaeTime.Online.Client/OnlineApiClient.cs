using Microsoft.Extensions.Options;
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

    public async Task<IReadOnlyList<OnlineLinkableSession>> GetLinkableSessions(CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await Send(HttpMethod.Get, OnlineApiRoutes.LinkableSessions, null, cancellationToken).ConfigureAwait(false);
        await EnsureSuccess(response).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<List<OnlineLinkableSession>>(cancellationToken).ConfigureAwait(false) ?? [];
    }

    public async Task<LinkSessionResponse> LinkSession(Guid onlineSessionId, LinkSessionRequest request, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await Send(HttpMethod.Post, OnlineApiRoutes.Link(onlineSessionId), request, cancellationToken).ConfigureAwait(false);
        await EnsureSuccess(response).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<LinkSessionResponse>(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("NaeTime Online didn't return the link.");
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

    /// <summary>Uploads a batch of the link's integration events, which NaeTime Online applies in order.</summary>
    /// <exception cref="OnlineSyncOutOfStepException">The events don't fit what NaeTime Online has, so the link needs starting again.</exception>
    public Task PostEvents(Guid linkId, SyncedEventBatch batch, CancellationToken cancellationToken = default)
        => Upload(HttpMethod.Post, OnlineApiRoutes.Events(linkId), batch, cancellationToken);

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
        string detail = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        string message = response.StatusCode switch
        {
            HttpStatusCode.Forbidden => "You're not an organiser of that club in NaeTime Online.",
            HttpStatusCode.NotFound => "That session no longer exists in NaeTime Online.",
            _ => $"NaeTime Online returned {(int)response.StatusCode} {response.ReasonPhrase}.",
        };
        throw new HttpRequestException(string.IsNullOrWhiteSpace(detail) || detail.Length > 300 ? message : $"{message} {detail}", null, response.StatusCode);
    }
}
