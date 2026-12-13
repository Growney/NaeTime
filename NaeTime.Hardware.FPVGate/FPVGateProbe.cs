using Microsoft.Extensions.Logging;
using NaeTime.Hardware.Abstractions;
using NaeTime.Hardware.FPVGate.Models;
using NaeTime.Hardware.FPVGate.Protocol;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace NaeTime.Hardware.FPVGate;

internal class FPVGateProbe(ILogger<FPVGateProbe> logger) : IFPVGateProbe
{
    public async Task<FPVGateProbeResult> ProbeNetworkGate(string host, ushort port, CancellationToken token = default)
    {
        using FPVGateHttpApi api = new(host, port);
        try
        {
            FPVGateInfo info = await api.GetInfoAsync(token).ConfigureAwait(false);
            if (info.Nodes.Count is 0 or > byte.MaxValue)
            {
                return new FPVGateProbeResult(false, null, info.FirmwareVersion, $"The gate reported {info.Nodes.Count} nodes");
            }
            return new FPVGateProbeResult(true, (byte)info.Nodes.Count, info.FirmwareVersion, null);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return new FPVGateProbeResult(false, null, null, $"{host} answered, but has no RotorHazard interface. FPVGate needs firmware 1.9.0 or later.");
        }
        catch (HttpRequestException ex) when (ex.InnerException is SocketException socket)
        {
            return new FPVGateProbeResult(false, null, null, $"Couldn't reach {host}:{port} ({socket.Message})");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new FPVGateProbeResult(false, null, null, $"{host}:{port} didn't answer in time");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or FormatException)
        {
            logger.LogDebug(ex, "Probing FPVGate {Host}:{Port} failed", host, port);
            return new FPVGateProbeResult(false, null, null, $"{host}:{port} didn't answer as an FPVGate: {ex.Message}");
        }
    }
}
