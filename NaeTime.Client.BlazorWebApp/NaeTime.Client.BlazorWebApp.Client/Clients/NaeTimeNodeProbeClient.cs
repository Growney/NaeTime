using System.Net.Http.Json;
using NaeTime.Hardware.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Client.Clients;

public class NaeTimeNodeProbeClient : INaeTimeNodeProbe
{
    private readonly HttpClient _http;

    public NaeTimeNodeProbeClient(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    public async Task<NaeTimeNodeProbeResult> ProbeNetworkNode(string host, ushort port, CancellationToken token = default)
    {
        var url = $"/api/node/probe-network?host={Uri.EscapeDataString(host)}&port={port}";
        NaeTimeNodeProbeResult? result = await _http.GetFromJsonAsync<NaeTimeNodeProbeResult>(url, token).ConfigureAwait(false);
        return result ?? new NaeTimeNodeProbeResult(false, null, null, "No response from the server");
    }
}
