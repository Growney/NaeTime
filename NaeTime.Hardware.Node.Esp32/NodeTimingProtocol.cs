using NaeTime.Bytes;
using NaeTime.Collections;
using NaeTime.Hardware.Abstractions;
using NaeTime.Hardware.Node.Esp32.Abstractions;
using System.Collections.Concurrent;

namespace NaeTime.Hardware.Node.Esp32;

/// <summary>
/// The node's passes and RSSI readings, and synchronising its clock. Every packet carrying the node's clock also carries its boot
/// id, so a restart of the node (and its clock) is never mistaken for the clock carrying on.
/// </summary>
public class NodeTimingProtocol(INodeCommunication communication, IReferenceClock clock, ClockSynchroniser synchroniser) : INodeTimingProtocol
{
    private readonly AwaitableQueue<ReceivedSignalStrengthIndicator?> _receivedSignalStrengthIndicators = new(5000);
    private readonly AwaitableQueue<Pass> _passQueue = new(5000);
    private readonly AwaitableQueue<NodePeak> _peakQueue = new(1000);
    private readonly AwaitableQueue<NodeLaneDetectionStatus> _detectionStatusQueue = new(5000);
    private readonly ConcurrentDictionary<uint, TaskCompletionSource<TimeSyncResponse>> _timeSyncWaiting = new();
    private int _timeSyncSequence;

    private readonly record struct TimeSyncResponse(uint BootId, ulong ReceivedTime, ulong SentTime, DateTime ResponseReceivedUtcTime);

    public ClockSynchroniser ClockSynchroniser { get; } = synchroniser;

    public Task<ReceivedSignalStrengthIndicator?> WaitForNextReceivedSignalStrengthIndicatorAsync(CancellationToken cancellationToken) => _receivedSignalStrengthIndicators.WaitForDequeueAsync(cancellationToken);
    public Task<Pass> WaitForNextPassAsync(CancellationToken cancellationToken) => _passQueue.WaitForDequeueAsync(cancellationToken);
    public Task<NodePeak?> WaitForNextPeakAsync(CancellationToken cancellationToken) => _peakQueue.WaitForDequeueAsync(cancellationToken);
    public Task<NodeLaneDetectionStatus> WaitForNextDetectionStatusAsync(CancellationToken cancellationToken) => _detectionStatusQueue.WaitForDequeueAsync(cancellationToken);

    public async Task<bool> SynchroniseClockAsync(TimeSpan timeout, CancellationToken token)
    {
        uint sequence = unchecked((uint)Interlocked.Increment(ref _timeSyncSequence));
        TaskCompletionSource<TimeSyncResponse> response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _timeSyncWaiting[sequence] = response;
        try
        {
            using MemoryStream memoryStream = new();
            using BinaryWriter writer = new(memoryStream);
            writer.Write(NodeProtocol.START_OF_RECORD);
            writer.WriteRecordType(RecordType.TIME_SYNC);
            writer.Write(sequence);
            writer.Write(NodeProtocol.END_OF_RECORD);
            byte[] packet = memoryStream.FinalisePacketData();

            // Taken as late as possible before sending, as the response is taken as early as possible after receiving.
            DateTime requestSentUtcTime = clock.UtcNow;
            await communication.SendAsync(packet, token).ConfigureAwait(false);

            TimeSyncResponse result = await response.Task.WaitAsync(timeout, token).ConfigureAwait(false);

            synchroniser.SetEpoch(result.BootId);
            synchroniser.AddRoundTrip(requestSentUtcTime, result.ResponseReceivedUtcTime, result.ReceivedTime, result.SentTime);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
        finally
        {
            _timeSyncWaiting.TryRemove(sequence, out _);
        }
    }

    void INodeTimingProtocol.HandleRecordData(RecordType commandId, ReadOnlySpanReader<byte> recordReader, DateTime receivedUtcTime)
    {
        switch (commandId)
        {
            case RecordType.LANE_PASS_EVENT:
                HandlePassEvent(recordReader, receivedUtcTime);
                break;
            case RecordType.NODE_STATUS:
                HandleStatus(recordReader, receivedUtcTime);
                break;
            case RecordType.LANE_DETECTION_STATUS:
                HandleDetectionStatus(recordReader, receivedUtcTime);
                break;
            case RecordType.LANE_PEAK_REJECTED:
                HandlePeakRejected(recordReader, receivedUtcTime);
                break;
        }
    }

    void INodeTimingProtocol.HandleResponseData(RecordType responseCode, RecordType commandId, ReadOnlySpanReader<byte> recordReader, DateTime receivedUtcTime)
    {
        if (commandId != RecordType.TIME_SYNC || responseCode != RecordType.RESPONSE)
        {
            return;
        }

        // sequence(4) boot_id(4) received_us(8) sent_us(8)
        uint sequence = recordReader.ReadUInt32();
        uint bootId = recordReader.ReadUInt32();
        ulong receivedTime = recordReader.ReadUInt64();
        ulong sentTime = recordReader.ReadUInt64();

        if (_timeSyncWaiting.TryGetValue(sequence, out TaskCompletionSource<TimeSyncResponse>? waiting))
        {
            waiting.TrySetResult(new TimeSyncResponse(bootId, receivedTime, sentTime, receivedUtcTime));
        }
    }

    // lane(1) pass_count(2) start_us(8) end_us(8) boot_id(4) [pass_us(8) peak_us(8) peak(2) floor(2) typical(2)]
    private void HandlePassEvent(ReadOnlySpanReader<byte> recordReader, DateTime receivedUtcTime)
    {
        byte lane = recordReader.ReadByte();
        _ = recordReader.ReadUInt16();
        ulong passStart = recordReader.ReadUInt64();
        ulong passEnd = recordReader.ReadUInt64();
        uint bootId = recordReader.ReadUInt32();

        if (!recordReader.HasData())
        {
            // Firmware that predates automatic detection: the middle of the time above the thresholds
            ulong passMiddle = passStart + ((passEnd - passStart) / 2);
            _passQueue.Enqueue(new Pass(lane, passMiddle, bootId, receivedUtcTime));
            return;
        }

        NodePeak peak = ReadPeakDetails(ref recordReader, lane, NodePeakVerdict.Accepted, passStart, passEnd, bootId, receivedUtcTime);
        _passQueue.Enqueue(new Pass(lane, peak.PassTime, bootId, receivedUtcTime));
        _peakQueue.Enqueue(peak);
    }

    // lane(1) verdict(1) start_us(8) end_us(8) boot_id(4) pass_us(8) peak_us(8) peak(2) floor(2) typical(2)
    private void HandlePeakRejected(ReadOnlySpanReader<byte> recordReader, DateTime receivedUtcTime)
    {
        byte lane = recordReader.ReadByte();
        NodePeakVerdict verdict = (NodePeakVerdict)recordReader.ReadByte();
        ulong start = recordReader.ReadUInt64();
        ulong end = recordReader.ReadUInt64();
        uint bootId = recordReader.ReadUInt32();
        _peakQueue.Enqueue(ReadPeakDetails(ref recordReader, lane, verdict, start, end, bootId, receivedUtcTime));
    }

    private static NodePeak ReadPeakDetails(ref ReadOnlySpanReader<byte> recordReader, byte lane, NodePeakVerdict verdict, ulong start, ulong end, uint bootId, DateTime receivedUtcTime)
    {
        ulong passTime = recordReader.ReadUInt64();
        ulong peakTime = recordReader.ReadUInt64();
        ushort peak = recordReader.ReadUInt16();
        ushort floor = recordReader.ReadUInt16();
        ushort typical = recordReader.ReadUInt16();
        return new NodePeak(lane, verdict, start, end, passTime, peakTime, peak, floor, typical, bootId, receivedUtcTime);
    }

    // current_us(8) boot_id(4) lane_count(1) then for each enabled lane:
    // lane(1) activity(1) flags(1) empty(2) floor(2) noise(2) movement(2) typical(2) entry(2) exit(2) peak(2)
    private void HandleDetectionStatus(ReadOnlySpanReader<byte> recordReader, DateTime receivedUtcTime)
    {
        ulong time = recordReader.ReadUInt64();
        uint bootId = recordReader.ReadUInt32();
        _ = recordReader.ReadByte();
        while (recordReader.HasData())
        {
            byte lane = recordReader.ReadByte();
            byte activity = recordReader.ReadByte();
            byte flags = recordReader.ReadByte();
            ushort empty = recordReader.ReadUInt16();
            ushort floor = recordReader.ReadUInt16();
            ushort noise = recordReader.ReadUInt16();
            ushort movement = recordReader.ReadUInt16();
            ushort typical = recordReader.ReadUInt16();
            ushort entry = recordReader.ReadUInt16();
            ushort exit = recordReader.ReadUInt16();
            ushort peak = recordReader.ReadUInt16();
            _detectionStatusQueue.Enqueue(new NodeLaneDetectionStatus(lane, activity, flags, empty, floor, noise, movement, typical, entry, exit, peak, time, bootId, receivedUtcTime));
        }
    }

    // current_us(8) boot_id(4) lane_count(1) enabled_lanes(1) then for each enabled lane: lane(1) read_us(8) rssi(2)
    private void HandleStatus(ReadOnlySpanReader<byte> recordReader, DateTime receivedUtcTime)
    {
        ulong currentTime = recordReader.ReadUInt64();
        uint bootId = recordReader.ReadUInt32();
        byte laneCount = recordReader.ReadByte();
        byte enabledLanes = recordReader.ReadByte();

        // The node's clock as it sent the status: a one way sample, used until round trips are answered.
        synchroniser.SetEpoch(bootId);
        synchroniser.AddOneWay(currentTime, receivedUtcTime);

        for (byte lane = 0; lane < laneCount; lane++)
        {
            if ((enabledLanes & (1 << lane)) == 0)
            {
                continue;
            }
            byte currentLane = recordReader.ReadByte();
            ulong rssiReadTime = recordReader.ReadUInt64();
            ushort rssi = recordReader.ReadUInt16();

            _receivedSignalStrengthIndicators.Enqueue(new ReceivedSignalStrengthIndicator(currentLane, rssi, rssiReadTime, bootId, receivedUtcTime));
        }
    }
}
