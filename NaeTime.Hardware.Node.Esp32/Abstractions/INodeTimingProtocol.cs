using NaeTime.Bytes;

namespace NaeTime.Hardware.Node.Esp32.Abstractions;
public interface INodeTimingProtocol
{
    /// <summary>Maps the node's clock onto the reference clock; fed by the node's status packets and <see cref="SynchroniseClockAsync"/>.</summary>
    ClockSynchroniser ClockSynchroniser { get; }

    Task<ReceivedSignalStrengthIndicator?> WaitForNextReceivedSignalStrengthIndicatorAsync(CancellationToken cancellationToken);
    Task<Pass> WaitForNextPassAsync(CancellationToken cancellationToken);
    /// <summary>Peaks the node found, passes and rejected ones (only from firmware with automatic detection).</summary>
    Task<NodePeak?> WaitForNextPeakAsync(CancellationToken cancellationToken);
    Task<NodeLaneDetectionStatus> WaitForNextDetectionStatusAsync(CancellationToken cancellationToken);

    /// <summary>Asks the node for its clock and adds the answer to <see cref="ClockSynchroniser"/>.</summary>
    /// <returns>False if the node didn't answer within <paramref name="timeout"/>.</returns>
    Task<bool> SynchroniseClockAsync(TimeSpan timeout, CancellationToken token);

    /// <param name="receivedUtcTime">When the bytes holding the record arrived, on the reference clock.</param>
    internal void HandleRecordData(RecordType commandId, ReadOnlySpanReader<byte> recordReader, DateTime receivedUtcTime);
    /// <param name="receivedUtcTime">When the bytes holding the response arrived, on the reference clock.</param>
    internal void HandleResponseData(RecordType responseCode, RecordType commandId, ReadOnlySpanReader<byte> recordReader, DateTime receivedUtcTime);
}
