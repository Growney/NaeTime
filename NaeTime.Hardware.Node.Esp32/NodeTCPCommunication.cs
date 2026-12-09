using NaeTime.Hardware.Node.Esp32.Abstractions;
using System.Net;
using System.Net.Sockets;

namespace NaeTime.Hardware.Node.Esp32;
public class NodeTCPCommunication : INodeCommunication
{
    private TcpClient? _client = new();
    private readonly byte[] _rxBuffer = new byte[1024];
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    // IP address or domain name. A domain name is looked up on every connect,
    // so the node is found again if its DHCP address changes.
    private readonly string _host;
    private readonly ushort _port;

    public NodeTCPCommunication(string host, ushort port)
    {
        _host = host;
        _port = port;
    }

    public async Task ConnectAsync(CancellationToken token)
    {
        _client?.Dispose();

        _client = new TcpClient
        {
            NoDelay = true
        };
        _client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        await _client.ConnectAsync(_host, _port, token).ConfigureAwait(false);
    }
    public Task DisconnectAsync(CancellationToken token)
    {
        if (_client != null)
        {
            _client.Dispose();
            _client = null;
        }

        return Task.CompletedTask;
    }

    public async Task<ReadOnlyMemory<byte>> ReceiveAsync(CancellationToken token)
    {
        if (_client == null)
        {
            throw new InvalidOperationException("Not connected");
        }

        NetworkStream stream = _client.GetStream();

        int readBytes = await stream.ReadAsync(_rxBuffer.AsMemory(), token).ConfigureAwait(false);

        if (readBytes == 0)
        {
            //A zero length read means the node has closed the connection
            throw new IOException("Connection closed by node");
        }

        return _rxBuffer.AsMemory(0, readBytes);
    }

    public async ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken token)
    {
        if (_client == null)
        {
            throw new InvalidOperationException("Not connected");
        }

        NetworkStream stream = _client.GetStream();

        // Commands and clock synchronisation are sent from different tasks, so packets mustn't interleave.
        await _sendLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(data, token).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }
}
