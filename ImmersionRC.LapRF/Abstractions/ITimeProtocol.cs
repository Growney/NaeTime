using NaeTime.Bytes;

namespace ImmersionRC.LapRF.Abstractions;

/// <param name="RequestSentUtcTime">When the request was sent, on the clock given to the protocol.</param>
/// <param name="ResponseReceivedUtcTime">When the answer arrived, on the clock given to the protocol.</param>
/// <param name="RealTimeClockTime">The LapRF's clock (microseconds) in its answer.</param>
public readonly record struct LapRFTime(DateTime RequestSentUtcTime, DateTime ResponseReceivedUtcTime, ulong RealTimeClockTime);

/// <summary>Asks the LapRF for its clock (the get time record, 0xDA0C, with an empty RTC_TIME field).</summary>
public interface ITimeProtocol
{
    /// <returns>Null if the LapRF didn't answer within <paramref name="timeout"/>.</returns>
    Task<LapRFTime?> RequestTimeAsync(TimeSpan timeout, CancellationToken token);

    internal void HandleRecordData(ReadOnlySpanReader<byte> recordReader, DateTime receivedUtcTime);
}
