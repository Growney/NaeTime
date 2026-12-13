using System.Net.Http.Json;
using NaeTime.Hardware.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Client.Clients;

public class FPVGateProbeClient : IFPVGateProbe
{
    private readonly HttpClient _http;

    public FPVGateProbeClient(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    public async Task<FPVGateProbeResult> ProbeNetworkGate(string host, ushort port, CancellationToken token = default)
    {
        string url = $"/api/fpvgate/probe-network?host={Uri.EscapeDataString(host)}&port={port}";
        FPVGateProbeResult? result = await _http.GetFromJsonAsync<FPVGateProbeResult>(url, token).ConfigureAwait(false);
        return result ?? new FPVGateProbeResult(false, null, null, "No response from the server");
    }
}
