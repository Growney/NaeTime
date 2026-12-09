using ImmersionRC.LapRF.Abstractions;
using System.Net;
using System.Net.Sockets;

namespace ImmersionRC.LapRF.Communication;
internal class LapRFEthernetCommunication : ILapRFCommunication
{
    private TcpClient? _client = new TcpClient();
    private readonly byte[] _rxBuffer = new byte[1024];
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    private readonly IPAddress _address;
    private readonly ushort _port;

    public LapRFEthernetCommunication(IPAddress address, ushort port)
    {
        _address = address;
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
        await _client.ConnectAsync(_address, _port, token).ConfigureAwait(false);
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
            //A zero length read means the timer has closed the connection
            throw new IOException("Connection closed by LapRF");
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

        // Commands and time requests are sent from different tasks, so records mustn't interleave.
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
