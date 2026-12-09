namespace ImmersionRC.LapRF.Abstractions;
public interface ILapRFProtocol
{
    IStatusProtocol StatusProtocol { get; }
    IPassingRecordProtocol PassingRecordProtocol { get; }
    IRadioFrequencySetupProtocol RadioFrequencySetupProtocol { get; }
    ITimeProtocol TimeProtocol { get; }

    Task RunAsync(CancellationToken token);

}
