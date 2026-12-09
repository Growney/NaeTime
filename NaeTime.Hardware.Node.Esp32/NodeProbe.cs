using NaeTime.Command.Abstractions;
using NaeTime.Hardware.Abstractions;

namespace NaeTime.Hardware.Node.Esp32;

/// <summary>
/// Opens a short-lived connection to a node to read its module configuration before the node is added.
/// The node accepts one client at a time, so this fails for a node that is already connected to a server.
/// </summary>
internal class NodeProbe : INaeTimeNodeProbe
{
    // Long enough for a node that is busy retuning its modules, short enough that old firmware (which never replies) doesn't stall a connection
    public static readonly TimeSpan ModuleConfigurationTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan _connectTimeout = TimeSpan.FromSeconds(5);

    public async Task<NaeTimeNodeProbeResult> ProbeNetworkNode(string host, ushort port, CancellationToken token = default)
    {
        string? hostError = NetworkHost.GetValidationError(host);
        if (hostError != null)
        {
            return new NaeTimeNodeProbeResult(false, null, null, hostError);
        }

        NodeTCPCommunication communication = new(NetworkHost.Normalize(host), port);
        NodeConfigurationProtocol configurationProtocol = new(communication);
        ReferenceClock clock = new();
        NodeProtocol protocol = new(communication, new NodeTimingProtocol(communication, clock, new ClockSynchroniser(hasExplicitEpochs: true)), configurationProtocol, clock);

        using CancellationTokenSource runSource = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task? runTask = null;
        try
        {
            using (CancellationTokenSource connectSource = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                connectSource.CancelAfter(_connectTimeout);
                try
                {
                    await communication.ConnectAsync(connectSource.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    return new NaeTimeNodeProbeResult(false, null, null, $"No answer from {host}:{port}");
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    return new NaeTimeNodeProbeResult(false, null, null, $"Could not connect to {host}:{port}: {ex.Message}");
                }
            }

            // Reads the node's replies until the probe is finished
            runTask = Task.Run(() => protocol.RunAsync(runSource.Token), CancellationToken.None);

            NaeTimeNodeModuleConfiguration? modules = await configurationProtocol.GetModuleConfiguration(ModuleConfigurationTimeout, token).ConfigureAwait(false);

            if (modules == null && runTask.IsCompleted)
            {
                // The node closed the connection, which it does when another client is already connected
                return new NaeTimeNodeProbeResult(false, null, null, $"{host}:{port} closed the connection; is it already connected to a server?");
            }

            return new NaeTimeNodeProbeResult(true, modules?.LaneCount, modules?.LanesPerModule, null);
        }
        finally
        {
            runSource.Cancel();
            await communication.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
            if (runTask != null)
            {
                try
                {
                    await runTask.ConfigureAwait(false);
                }
                catch
                {
                    // Cancelled or disconnected - expected when the probe ends
                }
            }
        }
    }
}
