using ImmersionRC.LapRF.Abstractions;
using NaeTime.Bytes;

namespace ImmersionRC.LapRF.Protocol;

/// <summary>
/// Asks the LapRF for its clock. The answer has no request id to match it with, so only one request is outstanding at a time, and
/// after one goes unanswered no more are sent for a while: an answer that turned up late would otherwise be taken as the answer to
/// the next request, and look like a very quick round trip.
/// </summary>
internal class TimeProtocol(ILapRFCommunication communication, Func<DateTime> utcNow) : ITimeProtocol
{
    private static readonly TimeSpan _quietAfterTimeout = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim _requestLock = new(1, 1);
    private readonly Lock _lock = new();
    private TaskCompletionSource<(ulong Time, DateTime ReceivedUtcTime)>? _waiting;
    private DateTime _quietUntilUtcTime = DateTime.MinValue;

    public async Task<LapRFTime?> RequestTimeAsync(TimeSpan timeout, CancellationToken token)
    {
        await _requestLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (utcNow() < _quietUntilUtcTime)
            {
                return null;
            }

            using MemoryStream memoryStream = new();
            using BinaryWriter writer = new(memoryStream);
            writer.Write(LapRFProtocol.START_OF_RECORD);
            writer.WriteRecordType(RecordType.LAPRF_TOR_TIME);
            writer.WriteEmptyField((byte)TimeField.RealTimeClockTime);
            writer.Write(LapRFProtocol.END_OF_RECORD);
            byte[] packet = memoryStream.FinalisePacketData();

            TaskCompletionSource<(ulong Time, DateTime ReceivedUtcTime)> waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
            DateTime sentUtcTime;
            lock (_lock)
            {
                _waiting = waiting;
            }
            try
            {
                // Taken as late as possible before sending, as the answer is stamped as early as possible after arriving.
                sentUtcTime = utcNow();
                await communication.SendAsync(packet, token).ConfigureAwait(false);

                (ulong time, DateTime receivedUtcTime) = await waiting.Task.WaitAsync(timeout, token).ConfigureAwait(false);
                return new LapRFTime(sentUtcTime, receivedUtcTime, time);
            }
            catch (TimeoutException)
            {
                _quietUntilUtcTime = utcNow() + _quietAfterTimeout;
                return null;
            }
            finally
            {
                lock (_lock)
                {
                    _waiting = null;
                }
            }
        }
        finally
        {
            _requestLock.Release();
        }
    }

    public void HandleRecordData(ReadOnlySpanReader<byte> recordReader, DateTime receivedUtcTime)
    {
        ulong? time = null;
        while (recordReader.HasData())
        {
            byte fieldSignature = recordReader.ReadByte();
            if (fieldSignature == LapRFProtocol.END_OF_RECORD)
            {
                break;
            }

            byte size = recordReader.ReadByte();
            if (fieldSignature == (byte)TimeField.RealTimeClockTime && size == sizeof(ulong))
            {
                time = recordReader.ReadUInt64();
            }
            else
            {
                for (int i = 0; i < size && recordReader.HasData(); i++)
                {
                    _ = recordReader.ReadByte();
                }
            }
        }

        if (!time.HasValue)
        {
            return;
        }

        lock (_lock)
        {
            // An answer nobody is waiting for (a late one, or a time set by other software) is ignored.
            _waiting?.TrySetResult((time.Value, receivedUtcTime));
        }
    }
}
