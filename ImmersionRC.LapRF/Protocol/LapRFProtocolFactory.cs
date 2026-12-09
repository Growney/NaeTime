using ImmersionRC.LapRF.Abstractions;

namespace ImmersionRC.LapRF.Protocol;
public class LapRFProtocolFactory : ILapRFProtocolFactory
{
    public ILapRFProtocol Create(ILapRFCommunication communication, Func<DateTime>? utcNow = null)
    {
        StatusProtocol statusProtocol = new();
        PassingRecordProtocol passingRecordProtocol = new();
        RadioFrequencySetupProtocol radioFrequencySetupProtocol = new(communication);
        Func<DateTime> clock = utcNow ?? (() => DateTime.UtcNow);
        TimeProtocol timeProtocol = new(communication, clock);

        LapRFProtocol protocol = new(communication, statusProtocol, passingRecordProtocol, radioFrequencySetupProtocol, timeProtocol, clock);

        return protocol;
    }
}
