using NaeTime.Bytes;
using NaeTime.Hardware.Node.Esp32.Abstractions;
using System.Collections.Concurrent;

namespace NaeTime.Hardware.Node.Esp32;

public class NodeConfigurationProtocol(INodeCommunication nodeCommunication) : INodeConfigurationProtocol
{
    private const int _timeoutInSeconds = 30;

    private readonly INodeCommunication _nodeCommunication = nodeCommunication ?? throw new ArgumentNullException(nameof(nodeCommunication));
    private ConcurrentDictionary<byte, ConcurrentDictionary<byte, ConcurrentQueue<TaskCompletionSource<bool>>>> _commandLaneAckWaiting = new();
    private ConcurrentDictionary<byte, ConcurrentQueue<TaskCompletionSource<bool>>> _commandAckWaiting = new();
    private ConcurrentDictionary<byte, ConcurrentDictionary<byte, ConcurrentQueue<TaskCompletionSource<byte[]>>>> _commandLaneDataWaiting = new();
    private ConcurrentDictionary<byte, ConcurrentQueue<TaskCompletionSource<byte[]>>> _commandDataWaiting = new();

    public ValueTask<bool> SetLaneFrequency(byte lane,byte? band, ushort frequencyInMHz, CancellationToken token = default)
    {
        using MemoryStream memoryStream = new();
        using BinaryWriter writer = new(memoryStream);

        writer.Write(NodeProtocol.START_OF_RECORD);

        writer.WriteRecordType(RecordType.TUNE_LANE);
        writer.Write(lane);
        writer.Write(band ?? 0);
        writer.Write(frequencyInMHz);

        writer.Write(NodeProtocol.END_OF_RECORD);
        byte[] finalisedData = memoryStream.FinalisePacketData();

        return SendWait<bool>(RecordType.TUNE_LANE, lane, finalisedData, token, _commandLaneAckWaiting);
    }

    private ValueTask<bool> SetNodeThreshold(RecordType commandId, byte lane, ushort threshold, CancellationToken token = default)
    {
        using MemoryStream memoryStream = new();
        using BinaryWriter writer = new(memoryStream);

        writer.Write(NodeProtocol.START_OF_RECORD);

        writer.WriteRecordType(commandId);
        writer.Write(lane);
        writer.Write(threshold);

        writer.Write(NodeProtocol.END_OF_RECORD);
        byte[] finalisedData = memoryStream.FinalisePacketData();

        return SendWait<bool>(commandId, lane, finalisedData, token, _commandLaneAckWaiting);
    }
    public ValueTask<bool> SetEntryThreshold(byte lane, ushort threshold, CancellationToken token = default)
       => SetNodeThreshold(RecordType.CONFIGURE_LANE_ENTRY_THRESHOLD, lane, threshold, token);
    public ValueTask<bool> SetExitThreshold(byte lane, ushort threshold, CancellationToken token = default)
        => SetNodeThreshold(RecordType.CONFIGURE_LANE_EXIT_THRESHOLD, lane, threshold, token);

    public ValueTask<bool> SetLaneEnabled(byte lane, bool isEnabled, CancellationToken token = default)
    {
        using MemoryStream memoryStream = new();
        using BinaryWriter writer = new(memoryStream);

        writer.Write(NodeProtocol.START_OF_RECORD);

        writer.WriteRecordType(RecordType.CONFIGURE_LANE_ENABLED);
        writer.Write(lane);
        writer.Write((byte)(isEnabled ? 1 : 0));

        writer.Write(NodeProtocol.END_OF_RECORD);
        byte[] finalisedData = memoryStream.FinalisePacketData();

        return SendWait<bool>(RecordType.CONFIGURE_LANE_ENABLED, lane, finalisedData, token, _commandLaneAckWaiting);
    }

    public ValueTask<bool> SetLanePassColour(byte lane, byte red, byte green, byte blue, ushort flashDurationMs, CancellationToken token = default)
    {
        using MemoryStream memoryStream = new();
        using BinaryWriter writer = new(memoryStream);

        writer.Write(NodeProtocol.START_OF_RECORD);

        writer.WriteRecordType(RecordType.CONFIGURE_LANE_PASS_COLOUR);
        writer.Write(lane);
        writer.Write(red);
        writer.Write(green);
        writer.Write(blue);
        writer.Write(flashDurationMs);

        writer.Write(NodeProtocol.END_OF_RECORD);
        byte[] finalisedData = memoryStream.FinalisePacketData();

        return SendWait<bool>(RecordType.CONFIGURE_LANE_PASS_COLOUR, lane, finalisedData, token, _commandLaneAckWaiting);
    }

    public ValueTask<bool> SetAdcAttenuation(byte attenuation, CancellationToken token = default)
    {
        using MemoryStream memoryStream = new();
        using BinaryWriter writer = new(memoryStream);

        writer.Write(NodeProtocol.START_OF_RECORD);

        writer.WriteRecordType(RecordType.CONFIGURE_ADC_ATTENUATION);
        writer.Write(attenuation);

        writer.Write(NodeProtocol.END_OF_RECORD);
        byte[] finalisedData = memoryStream.FinalisePacketData();

        return SendWait(RecordType.CONFIGURE_ADC_ATTENUATION, finalisedData, token, false, _commandAckWaiting);
    }

    public ValueTask<bool> SetLaneDetection(byte lane, NaeTime.Command.Abstractions.NodeDetectionSettings settings, CancellationToken token = default)
    {
        using MemoryStream memoryStream = new();
        using BinaryWriter writer = new(memoryStream);

        writer.Write(NodeProtocol.START_OF_RECORD);
        writer.WriteRecordType(RecordType.CONFIGURE_LANE_DETECTION);
        writer.Write(lane);
        NodeDetectionSettingsFormat.Write(writer, settings);
        writer.Write(NodeProtocol.END_OF_RECORD);
        byte[] finalisedData = memoryStream.FinalisePacketData();

        return SendWait<bool>(RecordType.CONFIGURE_LANE_DETECTION, lane, finalisedData, token, _commandLaneAckWaiting);
    }

    public ValueTask<bool> ResetLaneDetection(byte lane, CancellationToken token = default)
    {
        using MemoryStream memoryStream = new();
        using BinaryWriter writer = new(memoryStream);

        writer.Write(NodeProtocol.START_OF_RECORD);
        writer.WriteRecordType(RecordType.RESET_LANE_DETECTION);
        writer.Write(lane);
        writer.Write(NodeProtocol.END_OF_RECORD);
        byte[] finalisedData = memoryStream.FinalisePacketData();

        return SendWait<bool>(RecordType.RESET_LANE_DETECTION, lane, finalisedData, token, _commandLaneAckWaiting);
    }

    public async ValueTask<IReadOnlyList<NaeTimeNodeLaneDetection>?> GetLaneDetection(IEnumerable<byte> laneIds, TimeSpan timeout, CancellationToken token = default)
    {
        using MemoryStream memoryStream = new();
        using BinaryWriter writer = new(memoryStream);

        writer.Write(NodeProtocol.START_OF_RECORD);
        writer.WriteRecordType(RecordType.REQUEST_LANE_DETECTION);
        byte lanes = 0;
        foreach (byte lane in laneIds)
        {
            if (lane < 8)
            {
                lanes |= (byte)(1 << lane);
            }
        }
        writer.Write(lanes);
        writer.Write(NodeProtocol.END_OF_RECORD);
        byte[] finalisedData = memoryStream.FinalisePacketData();

        // Firmware that predates automatic detection never replies, so don't wait the full command timeout
        using CancellationTokenSource timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeoutSource.CancelAfter(timeout);

        byte[] responseData;
        try
        {
            responseData = await SendWait(RecordType.REQUEST_LANE_DETECTION, finalisedData, timeoutSource.Token, Array.Empty<byte>(), _commandDataWaiting).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return null;
        }

        if (responseData.Length == 0)
        {
            return null;
        }

        List<NaeTimeNodeLaneDetection> detections = new();
        ReadOnlySpanReader<byte> responseReader = new(responseData);
        int count = responseData.Length / (1 + NodeDetectionSettingsFormat.Size);
        for (int i = 0; i < count; i++)
        {
            byte lane = responseReader.ReadByte();
            detections.Add(new NaeTimeNodeLaneDetection(lane, NodeDetectionSettingsFormat.Read(ref responseReader)));
        }
        return detections;
    }

    public async ValueTask<NaeTimeNodeConfiguration?> GetNodeConfiguration(CancellationToken token = default)
    {
        using MemoryStream memoryStream = new();
        using BinaryWriter writer = new(memoryStream);

        writer.Write(NodeProtocol.START_OF_RECORD);
        writer.WriteRecordType(RecordType.REQUEST_NODE_CONFIGURATION);
        writer.Write(NodeProtocol.END_OF_RECORD);
        byte[] finalisedData = memoryStream.FinalisePacketData();

        byte[] responseData = await SendWait(RecordType.REQUEST_NODE_CONFIGURATION, finalisedData, token, Array.Empty<byte>(), _commandDataWaiting).ConfigureAwait(false);

        if (responseData.Length == 0)
        {
            // No response from the node, or firmware that predates node configuration
            return null;
        }

        ReadOnlySpanReader<byte> responseReader = new(responseData);
        return new NaeTimeNodeConfiguration(responseReader.ReadByte());
    }

    public async ValueTask<NaeTimeNodeModuleConfiguration?> GetModuleConfiguration(TimeSpan timeout, CancellationToken token = default)
    {
        using MemoryStream memoryStream = new();
        using BinaryWriter writer = new(memoryStream);

        writer.Write(NodeProtocol.START_OF_RECORD);
        writer.WriteRecordType(RecordType.REQUEST_MODULE_CONFIGURATION);
        writer.Write(NodeProtocol.END_OF_RECORD);
        byte[] finalisedData = memoryStream.FinalisePacketData();

        // Firmware that predates shared modules never replies, so don't wait the full command timeout
        using CancellationTokenSource timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeoutSource.CancelAfter(timeout);

        byte[] responseData;
        try
        {
            responseData = await SendWait(RecordType.REQUEST_MODULE_CONFIGURATION, finalisedData, timeoutSource.Token, Array.Empty<byte>(), _commandDataWaiting).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return null;
        }

        // lane_count(1) module_count(1) lanes_per_module(module_count)
        if (responseData.Length < 2 || responseData.Length < 2 + responseData[1])
        {
            return null;
        }

        ReadOnlySpanReader<byte> responseReader = new(responseData);
        byte laneCount = responseReader.ReadByte();
        byte moduleCount = responseReader.ReadByte();
        byte[] lanesPerModule = new byte[moduleCount];
        for (int module = 0; module < moduleCount; module++)
        {
            lanesPerModule[module] = responseReader.ReadByte();
        }

        return new NaeTimeNodeModuleConfiguration(laneCount, lanesPerModule);
    }

    public async ValueTask<IEnumerable<NaeTimeNodeLaneConfiguration>> GetLaneConfiguration(IEnumerable<byte> laneIds)
    {
        using MemoryStream memoryStream = new();
        using BinaryWriter writer = new(memoryStream);

        writer.Write(NodeProtocol.START_OF_RECORD);
        writer.WriteRecordType(RecordType.REQUEST_LANE_CONFIGURATIONS);

        byte lanes = 0;
        for(int i = 0; i < 8; i++)
        {
            if (laneIds.Contains((byte)i))
            {
                lanes |= (byte)(1 << i);
            }
        }
        writer.Write(lanes);
        writer.Write(NodeProtocol.END_OF_RECORD);
        byte[] finalisedData = memoryStream.FinalisePacketData();

        byte[] responseData = await SendWait<byte[]>(RecordType.REQUEST_LANE_CONFIGURATIONS, finalisedData, CancellationToken.None, Array.Empty<byte>(), _commandDataWaiting);

        List<NaeTimeNodeLaneConfiguration> configurations = new();

        if (responseData.Length == 0)
        {
            // No response from the node
            return configurations;
        }

        ReadOnlySpanReader<byte> responseReader = new(responseData);

        byte enabledLanes = responseReader.ReadByte();

        byte laneId = 0;
        while (responseReader.HasData())
        {
            byte bandId = responseReader.ReadByte();
            ushort frequencyInMHz = responseReader.ReadUInt16();
            ushort entryThreshold = responseReader.ReadUInt16();
            ushort exitThreshold = responseReader.ReadUInt16();
            byte red = responseReader.ReadByte();
            byte green = responseReader.ReadByte();
            byte blue = responseReader.ReadByte();
            ushort passFlashDurationMs = responseReader.ReadUInt16();
            uint passColour = PassColour.FromNode(red, green, blue, passFlashDurationMs);
            bool isEnabled = (enabledLanes & (1 << laneId)) != 0;
            configurations.Add(new NaeTimeNodeLaneConfiguration(laneId, bandId, frequencyInMHz,isEnabled, entryThreshold, exitThreshold, passColour));
            laneId++;
        }

        return configurations;
    }

    private ValueTask<T> SendWait<T>(RecordType command, byte lane, byte[] finalisedData, CancellationToken token, ConcurrentDictionary<byte, ConcurrentDictionary<byte, ConcurrentQueue<TaskCompletionSource<T>>>> sources)
    {
        ConcurrentDictionary<byte, ConcurrentQueue<TaskCompletionSource<T>>> commandWaiting = sources.GetOrAdd((byte)command, x => new ConcurrentDictionary<byte, ConcurrentQueue<TaskCompletionSource<T>>>());

        ConcurrentQueue<TaskCompletionSource<T>> laneQueue = commandWaiting.GetOrAdd(lane, x => new ConcurrentQueue<TaskCompletionSource<T>>());

        // A timed out lane command is treated as a failure (false for ack commands)
        return SendWait(laneQueue, finalisedData, token, default(T)!);
    }
    private ValueTask<T> SendWait<T>(RecordType command, byte[] finalisedData, CancellationToken token, T timeOut, ConcurrentDictionary<byte, ConcurrentQueue<TaskCompletionSource<T>>> sources)
    {
        ConcurrentQueue<TaskCompletionSource<T>> commandQueue = sources.GetOrAdd((byte)command, x => new ConcurrentQueue<TaskCompletionSource<T>>());

        return SendWait(commandQueue, finalisedData, token, timeOut);
    }

    /// <summary>
    /// Sends the data and waits for the matching response. Returns <paramref name="timeOut"/> if the node does not respond in time or the send fails,
    /// rather than throwing, so an unresponsive node can't take down the caller.
    /// </summary>
    private async ValueTask<T> SendWait<T>(ConcurrentQueue<TaskCompletionSource<T>> queue, byte[] finalisedData, CancellationToken token, T timeOut)
    {
        TaskCompletionSource<T> response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        queue.Enqueue(response);
        try
        {
            await _nodeCommunication.SendAsync(finalisedData, token).ConfigureAwait(false);
            return await response.Task.WaitAsync(TimeSpan.FromSeconds(_timeoutInSeconds), token).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return timeOut;
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            return timeOut;
        }
        finally
        {
            // Mark the source as finished so HandleResponse skips it instead of handing a later response to an abandoned waiter
            response.TrySetCanceled();
        }
    }
    public void HandleRecordData(RecordType commandId, ReadOnlySpanReader<byte> recordReader)
    {

    }

    private static bool IsSingleLaneCommand(RecordType recordType)
    {
        return recordType switch
        {
            RecordType.TUNE_LANE
            or RecordType.CONFIGURE_LANE_ENTRY_THRESHOLD
            or RecordType.CONFIGURE_LANE_EXIT_THRESHOLD
            or RecordType.CONFIGURE_LANE_ENABLED
            or RecordType.CONFIGURE_LANE_PASS_COLOUR
            or RecordType.CONFIGURE_LANE_DETECTION
            or RecordType.RESET_LANE_DETECTION => true,
            _ => false
        };
    }

    private static void HandleResponse<T>(RecordType commandId, ReadOnlySpanReader<byte> ackReader, T setResult, ConcurrentDictionary<byte, ConcurrentDictionary<byte, ConcurrentQueue<TaskCompletionSource<T>>>> laneWaiting, ConcurrentDictionary<byte, ConcurrentQueue<TaskCompletionSource<T>>> commandWaiting)
    {
        if (IsSingleLaneCommand(commandId))
        {

            if (!laneWaiting.TryGetValue((byte)commandId, out ConcurrentDictionary<byte, ConcurrentQueue<TaskCompletionSource<T>>>? laneAcks))
            {
                return;
            }

            byte laneId = ackReader.ReadByte();

            if (laneAcks.TryGetValue(laneId, out ConcurrentQueue<TaskCompletionSource<T>>? taskCompletionQueue))
            {
                CompleteNextWaiter(taskCompletionQueue, setResult);
            }
            return;
        }
        else if (commandWaiting.TryGetValue((byte)commandId, out ConcurrentQueue<TaskCompletionSource<T>>? taskCompletionQueue))
        {
            CompleteNextWaiter(taskCompletionQueue, setResult);
        }
    }
    /// <summary>
    /// Completes the oldest waiter that is still waiting, discarding any that have already timed out.
    /// </summary>
    private static void CompleteNextWaiter<T>(ConcurrentQueue<TaskCompletionSource<T>> queue, T setResult)
    {
        while (queue.TryDequeue(out TaskCompletionSource<T>? dequeuedAck))
        {
            if (dequeuedAck.TrySetResult(setResult))
            {
                return;
            }
        }
    }
    public void HandleResponseData(RecordType response, RecordType commandId, ReadOnlySpanReader<byte> recordReader)
    {
        if (response == RecordType.ACK)
        {
            HandleResponse(commandId, recordReader, true, _commandLaneAckWaiting, _commandAckWaiting);
        }
        else if (response == RecordType.ERROR)
        {
            HandleResponse(commandId, recordReader, false, _commandLaneAckWaiting, _commandAckWaiting);
        }
        else if (response == RecordType.RESPONSE)
        {
            byte[] data = recordReader.ReadRemaining();
            HandleResponse(commandId, recordReader, data, _commandLaneDataWaiting, _commandDataWaiting);
        }
    }

}
