using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NaeTime.Online.Abstractions;
using NaeTime.Online.Abstractions.Api;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace NaeTime.Online.Client.Authentication;

/// <summary>
/// Signs the device in to NaeTime Online with the OAuth 2.0 device authorization grant (RFC 8628): the device shows a short code that
/// the organiser approves on their phone or laptop, so the device never handles their password and needs no address the browser can
/// be sent back to. Access tokens are refreshed with the refresh token as they expire.
/// </summary>
public sealed class OnlineAuthenticationService : IDisposable
{
    public const string HttpClientName = "NaeTimeOnline";
    private const string DeviceCodeGrantType = "urn:ietf:params:oauth:grant-type:device_code";

    private sealed record DeviceFlow(string DeviceCode, string UserCode, string VerificationUri, string? VerificationUriComplete, DateTime ExpiresUtc, int IntervalSeconds);
    private sealed record TokenResult(string? AccessToken, string? RefreshToken, int ExpiresIn, string? Error, string? ErrorDescription);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly OnlineTokenStore _tokenStore;
    private readonly NaeTimeOnlineOptions _options;
    private readonly ILogger<OnlineAuthenticationService> _logger;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private readonly object _gate = new();

    private StoredOnlineAccount? _account;
    private DeviceFlow? _pending;
    private CancellationTokenSource? _pollCancellation;
    private string? _error;

    /// <summary>Raised when the device signs in or out.</summary>
    public event Action? Changed;

    public OnlineAuthenticationService(IHttpClientFactory httpClientFactory, OnlineTokenStore tokenStore, IOptions<NaeTimeOnlineOptions> options, ILogger<OnlineAuthenticationService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _tokenStore = tokenStore;
        _options = options.Value;
        _logger = logger;

        StoredOnlineAccount? stored = _tokenStore.Load();
        // A sign in to a different server than the one configured is no use.
        _account = stored?.ServerUrl == _options.BaseUrl ? stored : null;
    }

    public string ServerUrl => _options.BaseUrl;
    public bool IsConnected => _account != null;

    public OnlineAccountStatus GetStatus()
    {
        lock (_gate)
        {
            if (_account != null)
            {
                return new OnlineAccountStatus(ServerUrl, OnlineConnectionState.Connected, _account.UserName, null, null, null, null, null);
            }
            if (_pending != null)
            {
                return new OnlineAccountStatus(ServerUrl, OnlineConnectionState.AwaitingApproval, null, _pending.UserCode, _pending.VerificationUri, _pending.VerificationUriComplete, _pending.ExpiresUtc, null);
            }
            return new OnlineAccountStatus(ServerUrl, OnlineConnectionState.Disconnected, null, null, null, null, null, _error);
        }
    }

    /// <summary>Asks NaeTime Online for a code for the user to approve the device with, then waits in the background for them to.</summary>
    public async Task<OnlineAccountStatus> StartDeviceAuthorization(CancellationToken cancellationToken = default)
    {
        CancelPendingFlow();

        using HttpClient http = _httpClientFactory.CreateClient(HttpClientName);
        using FormUrlEncodedContent content = new(new Dictionary<string, string>
        {
            ["client_id"] = OnlineConstants.ClientId,
            ["scope"] = $"{OnlineConstants.SyncScope} offline_access",
        });

        JsonElement body;
        HttpResponseMessage response;
        try
        {
            response = await http.PostAsync(_options.GetUrl(OnlineConstants.DeviceAuthorizationPath), content, cancellationToken).ConfigureAwait(false);
            body = await ReadJson(response, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            SetError($"Couldn't reach NaeTime Online at {ServerUrl}: {ex.Message}");
            return GetStatus();
        }

        if (!response.IsSuccessStatusCode)
        {
            SetError(GetString(body, "error_description") ?? GetString(body, "error") ?? $"NaeTime Online refused the request ({(int)response.StatusCode}).");
            return GetStatus();
        }

        DeviceFlow flow = new(
            GetString(body, "device_code") ?? throw new InvalidOperationException("NaeTime Online didn't return a device code."),
            GetString(body, "user_code") ?? throw new InvalidOperationException("NaeTime Online didn't return a user code."),
            GetString(body, "verification_uri") ?? _options.GetUrl(OnlineConstants.VerificationPath),
            GetString(body, "verification_uri_complete"),
            DateTime.UtcNow.AddSeconds(GetInt(body, "expires_in") ?? 300),
            GetInt(body, "interval") ?? 5);

        CancellationTokenSource poll = new();
        lock (_gate)
        {
            _pending = flow;
            _error = null;
            _pollCancellation = poll;
        }
        _ = PollForApproval(flow, poll.Token);
        Changed?.Invoke();
        return GetStatus();
    }

    private async Task PollForApproval(DeviceFlow flow, CancellationToken cancellationToken)
    {
        int interval = Math.Max(1, flow.IntervalSeconds);
        try
        {
            while (DateTime.UtcNow < flow.ExpiresUtc)
            {
                await Task.Delay(TimeSpan.FromSeconds(interval), cancellationToken).ConfigureAwait(false);

                TokenResult result = await RequestToken(new Dictionary<string, string>
                {
                    ["grant_type"] = DeviceCodeGrantType,
                    ["device_code"] = flow.DeviceCode,
                    ["client_id"] = OnlineConstants.ClientId,
                }, cancellationToken).ConfigureAwait(false);

                if (result.AccessToken != null)
                {
                    await CompleteSignIn(result, cancellationToken).ConfigureAwait(false);
                    return;
                }

                switch (result.Error)
                {
                    case "authorization_pending":
                        continue;
                    case "slow_down":
                        interval += 5;
                        continue;
                    case "access_denied":
                        FailFlow(flow, "The sign in was declined.");
                        return;
                    default:
                        FailFlow(flow, result.ErrorDescription ?? result.Error ?? "The sign in failed.");
                        return;
                }
            }
            FailFlow(flow, "The code expired before it was approved. Connect again for a new one.");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Signing in to NaeTime Online failed");
            FailFlow(flow, ex.Message);
        }
    }

    private async Task CompleteSignIn(TokenResult tokens, CancellationToken cancellationToken)
    {
        OnlineUser? user = null;
        using (HttpClient http = _httpClientFactory.CreateClient(HttpClientName))
        using (HttpRequestMessage request = new(HttpMethod.Get, _options.GetUrl(OnlineApiRoutes.Me)))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
            using HttpResponseMessage response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                user = await response.Content.ReadFromJsonAsync<OnlineUser>(cancellationToken).ConfigureAwait(false);
            }
        }

        StoredOnlineAccount account = new(ServerUrl, tokens.AccessToken!, tokens.RefreshToken, DateTime.UtcNow.AddSeconds(tokens.ExpiresIn), user?.Id, user?.UserName);
        _tokenStore.Save(account);
        lock (_gate)
        {
            _account = account;
            _pending = null;
            _error = null;
        }
        _logger.LogInformation("Signed in to NaeTime Online as {UserName}", user?.UserName);
        Changed?.Invoke();
    }

    /// <summary>
    /// An access token for NaeTime Online, refreshed first if it's about to expire; null when the device isn't signed in (or the sign
    /// in was revoked, in which case the device is signed out).
    /// </summary>
    public async Task<string?> GetAccessToken(CancellationToken cancellationToken = default)
    {
        await _tokenLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StoredOnlineAccount? account = _account;
            if (account == null)
            {
                return null;
            }
            if (account.AccessTokenExpiresUtc > DateTime.UtcNow.AddMinutes(1))
            {
                return account.AccessToken;
            }
            if (account.RefreshToken == null)
            {
                SignOut("The sign in to NaeTime Online expired. Connect again.");
                return null;
            }

            TokenResult result = await RequestToken(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = account.RefreshToken,
                ["client_id"] = OnlineConstants.ClientId,
            }, cancellationToken).ConfigureAwait(false);

            if (result.AccessToken == null)
            {
                if (result.Error is "invalid_grant" or "invalid_client" or "unauthorized_client")
                {
                    SignOut("The sign in to NaeTime Online was revoked or has expired. Connect again.");
                    return null;
                }
                throw new HttpRequestException($"Couldn't refresh the NaeTime Online sign in: {result.ErrorDescription ?? result.Error}");
            }

            StoredOnlineAccount refreshed = account with
            {
                AccessToken = result.AccessToken,
                // Refresh tokens are rolled: each use returns a new one.
                RefreshToken = result.RefreshToken ?? account.RefreshToken,
                AccessTokenExpiresUtc = DateTime.UtcNow.AddSeconds(result.ExpiresIn),
            };
            _tokenStore.Save(refreshed);
            _account = refreshed;
            return refreshed.AccessToken;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    /// <summary>The server rejected the access token, so the next request refreshes it first.</summary>
    internal void AccessTokenRejected()
    {
        lock (_gate)
        {
            if (_account != null)
            {
                _account = _account with { AccessTokenExpiresUtc = DateTime.MinValue };
            }
        }
    }

    public void SignOut() => SignOut(null);

    private void SignOut(string? reason)
    {
        CancelPendingFlow();
        lock (_gate)
        {
            _account = null;
            _pending = null;
            _error = reason;
        }
        _tokenStore.Clear();
        Changed?.Invoke();
    }

    private async Task<TokenResult> RequestToken(Dictionary<string, string> form, CancellationToken cancellationToken)
    {
        using HttpClient http = _httpClientFactory.CreateClient(HttpClientName);
        using FormUrlEncodedContent content = new(form);
        using HttpResponseMessage response = await http.PostAsync(_options.GetUrl(OnlineConstants.TokenPath), content, cancellationToken).ConfigureAwait(false);
        JsonElement body = await ReadJson(response, cancellationToken).ConfigureAwait(false);

        if (response.IsSuccessStatusCode && GetString(body, "access_token") is string accessToken)
        {
            return new TokenResult(accessToken, GetString(body, "refresh_token"), GetInt(body, "expires_in") ?? 3600, null, null);
        }
        return new TokenResult(null, null, 0, GetString(body, "error") ?? $"http_{(int)response.StatusCode}", GetString(body, "error_description"));
    }

    private void FailFlow(DeviceFlow flow, string error)
    {
        lock (_gate)
        {
            if (_pending != flow)
            {
                return;
            }
            _pending = null;
            _error = error;
        }
        Changed?.Invoke();
    }

    private void SetError(string error)
    {
        lock (_gate)
        {
            _pending = null;
            _error = error;
        }
        Changed?.Invoke();
    }

    private void CancelPendingFlow()
    {
        CancellationTokenSource? poll;
        lock (_gate)
        {
            poll = _pollCancellation;
            _pollCancellation = null;
            _pending = null;
        }
        poll?.Cancel();
        poll?.Dispose();
    }

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text))
        {
            return default;
        }
        try
        {
            using JsonDocument document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private static string? GetString(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? GetInt(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int number) ? number : null;

    public void Dispose()
    {
        CancelPendingFlow();
        _tokenLock.Dispose();
    }
}
