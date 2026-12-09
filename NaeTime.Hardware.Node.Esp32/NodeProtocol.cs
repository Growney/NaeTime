using NaeTime.Bytes;
using NaeTime.Hardware.Abstractions;
using NaeTime.Hardware.Node.Esp32.Abstractions;

namespace NaeTime.Hardware.Node.Esp32;
public class NodeProtocol(INodeCommunication communication, INodeTimingProtocol timingProtocol, INodeConfigurationProtocol configurationProtocol, IReferenceClock clock) : INodeProtocol
{
    public const byte START_OF_RECORD = 0x5a;
    public const byte END_OF_RECORD = 0x5b;
    public const byte ESCAPE = 0x5c;
    public const byte CTRL_C = 0x03; //we must escape this so that it doesn't reset the device when we use std in
    public const byte ESCAPED_ADDER = 0x40;
    public static readonly DataEscaper DataEscaper = new(ESCAPE, ESCAPED_ADDER, 1, 1, START_OF_RECORD, END_OF_RECORD, ESCAPE, CTRL_C);

    private readonly INodeCommunication _communication = communication ?? throw new ArgumentNullException(nameof(communication));
    public INodeTimingProtocol TimingProtocol { get; } = timingProtocol;
    public INodeConfigurationProtocol ConfigurationProtocol { get; } = configurationProtocol;
    private readonly CRC16 _crc16 = new();
    private readonly IReferenceClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    // When the bytes being processed arrived, so timing records are stamped with it rather than when they were parsed.
    private DateTime _receivedUtcTime;

    private readonly Stack<byte> _receivedStack = new();

    private readonly byte[] _packet = new byte[2096];

    //The node streams a status record continuously, so silence for this long means the connection is dead
    private static readonly TimeSpan _receiveTimeout = TimeSpan.FromSeconds(5);

    public async Task RunAsync(CancellationToken token)
    {
        //Discard any partial record left over from a previous connection
        _receivedStack.Clear();

        using PeriodicTimer timer = new(TimeSpan.FromMilliseconds(10));
        long lastReceivedTicks = Environment.TickCount64;
        while (!token.IsCancellationRequested)
        {
            ReadOnlyMemory<byte> data;
            using (CancellationTokenSource receiveTimeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                receiveTimeout.CancelAfter(_receiveTimeout);
                try
                {
                    data = await _communication.ReceiveAsync(receiveTimeout.Token).ConfigureAwait(false);
                    _receivedUtcTime = _clock.UtcNow;
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    throw new TimeoutException($"No data received from node for {_receiveTimeout.TotalSeconds} seconds");
                }
            }

            if (data.Length == 0 && Environment.TickCount64 - lastReceivedTicks > _receiveTimeout.TotalMilliseconds)
            {
                throw new TimeoutException($"No data received from node for {_receiveTimeout.TotalSeconds} seconds");
            }

            if (data.Length > 0)
            {
                lastReceivedTicks = Environment.TickCount64;
                if (!token.IsCancellationRequested)
                {
                    for (int i = 0; i < data.Length; i++)
                    {
                        ProcessByte(data.Span[i]);
                    }
                }
            }
            else
            {
                await timer.WaitForNextTickAsync(token).ConfigureAwait(false);
            }
        }
    }

    private void ProcessByte(byte dataByte)
    {
        if (dataByte == START_OF_RECORD)
        {
            HandleStartOfRecord();
        }
        else if (dataByte == END_OF_RECORD)
        {
            HandleEndOfRecord();
        }
        else
        {
            _receivedStack.Push(dataByte);
        }
    }

    private void HandleStartOfRecord()
    {
        if (_receivedStack.TryPeek(out byte previousByte))
        {
            if (previousByte != ESCAPE)
            {
                _receivedStack.Clear();
            }
        }

        _receivedStack.Push(START_OF_RECORD);
    }
    private void HandleEndOfRecord()
    {
        if (_receivedStack.TryPeek(out byte previousByte))
        {
            _receivedStack.Push(END_OF_RECORD);
            if (previousByte != ESCAPE)
            {
                ReadOnlySpan<byte> packetData = BuildRecord();
                HandleRecord(packetData);
            }
        }
    }

    private ReadOnlySpan<byte> BuildRecord()
    {
        int index = _receivedStack.Count - 1;
        int recordLength = 0;
        while (_receivedStack.Count > 0)
        {
            _packet[index] = _receivedStack.Pop();
            index--;
            recordLength++;
        }

        return _packet.AsSpan()[..recordLength];
    }

    private void HandleRecord(ReadOnlySpan<byte> packetSpan)
    {
        byte[] packetData = DataEscaper.UnEscape(packetSpan);

        if (packetData[0] != START_OF_RECORD)
        {
            //something has gone wrong the record should always start with a start of record
            return;
        }

        if (packetData[^1] != END_OF_RECORD)
        {
            //something has gone wrong the record should always end with an end of record
            return;
        }

        Span<byte> payloadData = packetData[1..^1];

        RecordHeader recordHeader = RecordHeader.Read(payloadData);
        RecordHeader.SetRecordCRC(payloadData, 0);

        ushort recordCRC = _crc16.Calculate(payloadData);

        if (recordCRC != recordHeader.RecordCRC)
        {
            return;
        }

        Span<byte> recordData = payloadData[RecordHeader.GetDataStartLocation()..];

        ReadOnlySpanReader<byte> recordReader = new(recordData);

        switch (recordHeader.RecordType)
        {
            case RecordType.ACK:
            case RecordType.ERROR:
            case RecordType.RESPONSE:
                RecordType responseCommand = (RecordType)recordReader.ReadByte();
                switch (responseCommand)
                {
                    case RecordType.TUNE_LANE:
                    case RecordType.CONFIGURE_LANE_ENTRY_THRESHOLD:
                    case RecordType.CONFIGURE_LANE_EXIT_THRESHOLD:
                    case RecordType.CONFIGURE_LANE_ENABLED:
                    case RecordType.CONFIGURE_LANE_PASS_COLOUR:
                    case RecordType.REQUEST_LANE_CONFIGURATIONS:
                    case RecordType.CONFIGURE_ADC_ATTENUATION:
                    case RecordType.REQUEST_NODE_CONFIGURATION:
                    case RecordType.REQUEST_MODULE_CONFIGURATION:
                    case RecordType.CONFIGURE_LANE_DETECTION:
                    case RecordType.REQUEST_LANE_DETECTION:
                    case RecordType.RESET_LANE_DETECTION:
                        ConfigurationProtocol.HandleResponseData(recordHeader.RecordType,responseCommand, recordReader);
                        break;
                    case RecordType.TIME_SYNC:
                        TimingProtocol.HandleResponseData(recordHeader.RecordType, responseCommand, recordReader, _receivedUtcTime);
                        break;
                    default:
                        break;
                }
                break;
            case RecordType.NODE_STATUS:
            case RecordType.LANE_PASS_EVENT:
            case RecordType.LANE_DETECTION_STATUS:
            case RecordType.LANE_PEAK_REJECTED:
                TimingProtocol.HandleRecordData(recordHeader.RecordType, recordReader, _receivedUtcTime);
                break;
            default:
                break;
        }
    }
}
