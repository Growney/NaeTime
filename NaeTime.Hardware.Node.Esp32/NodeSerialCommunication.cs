
using NaeTime.Hardware.Node.Esp32.Abstractions;
using System.IO.Ports;

namespace NaeTime.Hardware.Node.Esp32;
internal class NodeSerialCommunication(string commPort) : INodeCommunication
{
    private readonly string _commPort = commPort ?? throw new ArgumentNullException(nameof(commPort));
    private readonly byte[] _rxBuffer = new byte[1024];
    private readonly Lock _sendLock = new();
    private SerialPort? _serialPort;

    public Task ConnectAsync(CancellationToken token)
    {
        _serialPort?.Dispose();
        _serialPort = new SerialPort(_commPort, 115200);
        _serialPort.Open();

        return Task.CompletedTask;
    }
    public Task DisconnectAsync(CancellationToken token)
    {
        _serialPort?.Dispose();
        _serialPort = null;
        return Task.CompletedTask;
    }
    async Task<ReadOnlyMemory<byte>> INodeCommunication.ReceiveAsync(CancellationToken token)
    {
        if (_serialPort is null)
        {
            throw new InvalidOperationException("Serial port is not open");
        }

        int readBytes = await _serialPort.BaseStream.ReadAsync(_rxBuffer.AsMemory(), token).ConfigureAwait(false);

        return _rxBuffer.AsMemory(0, readBytes);
    }
    ValueTask INodeCommunication.SendAsync(ReadOnlyMemory<byte> data, CancellationToken token)
    {
        if (_serialPort is null)
        {
            throw new InvalidOperationException("Serial port is not open");
        }
        // Commands and clock synchronisation are sent from different tasks, so packets mustn't interleave.
        lock (_sendLock)
        {
            _serialPort.BaseStream.Write(data.Span);
        }
        return ValueTask.CompletedTask;
    }
}
