using NaeTime.Hardware.FPVGate.Models;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace NaeTime.Hardware.FPVGate.Protocol;

/// <summary>The gate's clock read by asking for it, and when the question was asked and answered on the reference clock.</summary>
internal readonly record struct FPVGateClockReading(DateTime RequestSentUtcTime, DateTime ResponseReceivedUtcTime, ulong HardwareTime);

/// <summary>
/// The RotorHazard interface in FPVGate's firmware (1.9.0 on), over HTTP:
/// <list type="bullet">
/// <item>GET /api/rh/info: firmware, frequency range and each node's frequency and Enter At / Exit At levels.</item>
/// <item>GET /api/rh/clock: the gate's clock (microseconds since it started). Asking also links the gate: it only sends passes while
/// its clock has been asked for in the last 15 seconds.</item>
/// <item>POST /api/rh/node {"node", "frequency", "enter", "exit"}: sets a node (any value can be left out), answering with what it stored.</item>
/// <item>GET /api/rh/events: server-sent events, rhPass for each pass and rhRssi with every node's RSSI.</item>
/// </list>
/// The gate is an ESP32, so requests are made one at a time on one connection, with the event stream on another.
/// </summary>
internal sealed class FPVGateHttpApi : IDisposable
{
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(2);

    private readonly HttpClient _requests;
    private readonly HttpClient _events;
    private readonly SemaphoreSlim _requestLock = new(1, 1);

    public FPVGateHttpApi(string host, ushort port)
    {
        // UriBuilder puts an IPv6 address in brackets
        Uri baseAddress = new UriBuilder(Uri.UriSchemeHttp, host, port).Uri;

        _requests = new HttpClient(new SocketsHttpHandler
        {
            MaxConnectionsPerServer = 1,
            ConnectTimeout = RequestTimeout,
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(15),
        })
        {
            BaseAddress = baseAddress,
            Timeout = Timeout.InfiniteTimeSpan,
        };

        _events = new HttpClient(new SocketsHttpHandler
        {
            ConnectTimeout = RequestTimeout,
        })
        {
            BaseAddress = baseAddress,
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    public Task<FPVGateInfo> GetInfoAsync(CancellationToken token)
        => SendAsync(() => new HttpRequestMessage(HttpMethod.Get, "/api/rh/info"), FPVGateMessages.ParseInfo, token);

    /// <param name="now">The reference clock.</param>
    public async Task<FPVGateClockReading> GetClockAsync(Func<DateTime> now, CancellationToken token)
    {
        // The lock is waited for before the clock is read, so waiting for another request isn't counted as round trip
        await _requestLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(RequestTimeout);

            using HttpRequestMessage request = new(HttpMethod.Get, "/api/rh/clock");
            DateTime sent = now();
            using HttpResponseMessage response = await _requests.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false);
            DateTime received = now();
            response.EnsureSuccessStatusCode();

            string json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            return new FPVGateClockReading(sent, received, FPVGateMessages.ParseClock(json));
        }
        finally
        {
            _requestLock.Release();
        }
    }

    /// <summary>Sets a node's settings; those that are null are left as they are.</summary>
    /// <param name="frequencyInMHz">0 turns the node off on a multi-pilot gate.</param>
    /// <returns>The node as the gate stored it.</returns>
    public Task<FPVGateNode> SetNodeAsync(byte node, int? frequencyInMHz, byte? entryThreshold, byte? exitThreshold, CancellationToken token)
    {
        Dictionary<string, int> body = new() { ["node"] = node };
        if (frequencyInMHz is int frequency)
        {
            body["frequency"] = frequency;
        }
        if (entryThreshold is byte entry)
        {
            body["enter"] = entry;
        }
        if (exitThreshold is byte exit)
        {
            body["exit"] = exit;
        }
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(body);

        return SendAsync(() =>
        {
            ByteArrayContent content = new(json);
            // Exactly as the RotorHazard plugin sends it, which the gate's JSON handler expects
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            return new HttpRequestMessage(HttpMethod.Post, "/api/rh/node") { Content = content };
        }, FPVGateMessages.ParseNode, token);
    }

    /// <summary>Opens the gate's event stream. It's only sent to a client that says it accepts one.</summary>
    /// <param name="apiVersion">The gate's API version, from its info.</param>
    public async Task<HttpResponseMessage> OpenEventsAsync(int apiVersion, CancellationToken token)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, apiVersion >= 2 ? "/api/rh/events" : "/events");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(RequestTimeout);
        HttpResponseMessage response = await _events.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        try
        {
            response.EnsureSuccessStatusCode();
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private async Task<T> SendAsync<T>(Func<HttpRequestMessage> createRequest, Func<string, T> parse, CancellationToken token)
    {
        await _requestLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(RequestTimeout);

            using HttpRequestMessage request = createRequest();
            using HttpResponseMessage response = await _requests.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            string json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            return parse(json);
        }
        finally
        {
            _requestLock.Release();
        }
    }

    public void Dispose()
    {
        _requests.Dispose();
        _events.Dispose();
        _requestLock.Dispose();
    }
}
