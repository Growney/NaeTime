namespace ImmersionRC.LapRF.Abstractions;

public interface ILapRFProtocolFactory
{
    /// <param name="utcNow">The clock records are stamped with as they arrive; the system clock if not given.</param>
    ILapRFProtocol Create(ILapRFCommunication communication, Func<DateTime>? utcNow = null);
}
