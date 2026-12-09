using ImmersionRC.LapRF.Abstractions;
using NaeTime.Bytes;

namespace ImmersionRC.LapRF.Protocol;
internal partial class LapRFProtocol(ILapRFCommunication communication,
    IStatusProtocol statusProtocol,
    IPassingRecordProtocol passingRecordProtocol,
    IRadioFrequencySetupProtocol radioFrequencySetupProtocol,
    ITimeProtocol timeProtocol,
    Func<DateTime> utcNow) : ILapRFProtocol
{
    private readonly Func<DateTime> _utcNow = utcNow ?? throw new ArgumentNullException(nameof(utcNow));
    // When the bytes being processed arrived, so records are stamped with it rather than when they were parsed.
    private DateTime _receivedUtcTime;

    public static byte GetTransponderId(byte lane)
    {
        return (byte)(lane + 1);
    }
    public static byte GetLaneId(byte transponderId)
    {
        return (byte)(transponderId - 1);
    }

    public const byte START_OF_RECORD = 0x5a;
    public const byte END_OF_RECORD = 0x5b;
    public const byte ESCAPE = 0x5c;
    public const byte ESCAPED_ADDER = 0x40;
    public static readonly DataEscaper DataEscaper = new(ESCAPE, ESCAPED_ADDER, 1, 1, START_OF_RECORD, END_OF_RECORD, ESCAPE);

    private readonly ILapRFCommunication _communication = communication ?? throw new ArgumentNullException(nameof(communication));
    private readonly Crc16 _crc16 = new();

    private readonly Stack<byte> _receivedStack = new();

    private readonly byte[] _packet = new byte[2096];

    public IStatusProtocol StatusProtocol { get; } = statusProtocol;
    public IPassingRecordProtocol PassingRecordProtocol { get; } = passingRecordProtocol;
    public IRadioFrequencySetupProtocol RadioFrequencySetupProtocol { get; } = radioFrequencySetupProtocol;
    public ITimeProtocol TimeProtocol { get; } = timeProtocol;

    //The LapRF streams status records continuously, so silence for this long means the connection is dead
    private static readonly TimeSpan _receiveTimeout = TimeSpan.FromSeconds(10);

    public async Task RunAsync(CancellationToken token)
    {
        //Discard any partial record left over from a previous connection
        _receivedStack.Clear();

        // Reads as soon as data arrives (the read waits for it), so the arrival times used to synchronise the LapRF's clock aren't
        // held back by a polling interval.
        while (!token.IsCancellationRequested)
        {
            ReadOnlyMemory<byte> data;
            using (CancellationTokenSource receiveTimeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                receiveTimeout.CancelAfter(_receiveTimeout);
                try
                {
                    data = await _communication.ReceiveAsync(receiveTimeout.Token).ConfigureAwait(false);
                    _receivedUtcTime = _utcNow();
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    throw new TimeoutException($"No data received from LapRF for {_receiveTimeout.TotalSeconds} seconds");
                }
            }

            if (!token.IsCancellationRequested)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    try
                    {
                        ProcessByte(data.Span[i]);
                    }
                    catch
                    {
                        //TODO Do something with erroring bytes
                    }
                }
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
            if (previousByte != ESCAPE)
            {
                _receivedStack.Push(END_OF_RECORD);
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

        RecordHeader recordHeader = RecordHeader.Read(packetData);
        RecordHeader.SetRecordCRC(packetData, 0);

        ushort recordCRC = _crc16.Compute(packetData, packetData.Length);

        if (recordCRC != recordHeader.RecordCRC)
        {
            //invalid crc
            return;
        }

        Span<byte> recordData = packetData.AsSpan()[RecordHeader.GetDataStartLocation()..];

        ReadOnlySpanReader<byte> recordReader = new(recordData);

        switch (recordHeader.RecordType)
        {
            case RecordType.LAPRF_TOR_ERROR:
                break;
            case RecordType.LAPRF_TOR_RSSI:
                break;
            case RecordType.LAPRF_TOR_RFSETUP:
                RadioFrequencySetupProtocol.HandleRecordData(recordReader);
                break;
            case RecordType.LAPRF_TOR_STATE_CONTROL:
                break;
            case RecordType.LAPRF_TOR_PASSING:
                PassingRecordProtocol.HandleRecordData(recordReader, _receivedUtcTime);
                break;
            case RecordType.LAPRF_TOR_SETTINGS:
                break;
            case RecordType.LAPRF_TOR_STATUS:
                StatusProtocol.HandleRecordData(recordReader, _receivedUtcTime);
                break;
            case RecordType.LAPRF_TOR_TIME:
                TimeProtocol.HandleRecordData(recordReader, _receivedUtcTime);
                break;
            default:
                break;
        }
    }
}
