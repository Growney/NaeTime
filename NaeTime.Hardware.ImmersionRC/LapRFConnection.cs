using ImmersionRC.LapRF;
using ImmersionRC.LapRF.Abstractions;
using NaeTime.Command.Abstractions;
using NaeTime.Hardware;
using NaeTime.Hardware.Abstractions;
using NaeTime.Hardware.ImmersionRC.Abstractions;
using NaeTime.Hardware.ImmersionRC.Models;

namespace NaeTime.Hardware.ImmersionRC;
internal class LapRFConnection : ILapRFConnection
{

    private readonly ILapRFCommunication _communication;
    private readonly ILapRFProtocol _protocol;
    private readonly IReferenceClock _clock;
    private readonly ClockSyncMonitor _clockSyncMonitor;
    // The LapRF has no boot id, so restarts are spotted from its clock jumping. Its clock is synchronised by asking it for the time
    // (the get time record), and from the timestamps on its status records, which also check the time answers are from the same
    // clock as its passes (if not they're thrown away and the status timestamps are used on their own).
    private readonly ClockSynchroniser _clockSynchroniser = new(hasExplicitEpochs: false);
    private DateTime _connectedUtcTime;

    // A few time requests a second, more often just after connecting so the clock is synchronised quickly.
    private const int _syncRequestsPerRound = 3;
    private static readonly TimeSpan _syncRoundInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan _initialSyncRoundInterval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan _initialSyncPeriod = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan _syncResponseTimeout = TimeSpan.FromMilliseconds(250);
    private readonly IDetectionCommandHandler _detectionCommandHandler;
    private readonly IImmersionRCLapRFCommandHandler _commandHandler;
    private readonly IRssiChannel _rssiChannel;
    private readonly Guid _timerId;

    private CancellationTokenSource? _cancellationTokenSource;
    public bool IsConnected { get; private set; }

    private Task[] _runningTasks = [];

    public LapRFConnection(Guid timerId, IReferenceClock clock, ClockSyncMonitor clockSyncMonitor, ILapRFCommunication communication, ILapRFProtocol protocol, IDetectionCommandHandler detectionCommandHandler, IImmersionRCLapRFCommandHandler commandHandler, IRssiChannel rssiChannel)
    {
        _timerId = timerId;

        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _clockSyncMonitor = clockSyncMonitor ?? throw new ArgumentNullException(nameof(clockSyncMonitor));
        _communication = communication ?? throw new ArgumentNullException(nameof(communication));
        _protocol = protocol ?? throw new ArgumentNullException(nameof(protocol));
        _detectionCommandHandler = detectionCommandHandler ?? throw new ArgumentNullException(nameof(detectionCommandHandler));
        _commandHandler = commandHandler ?? throw new ArgumentNullException(nameof(commandHandler));

        _cancellationTokenSource = new CancellationTokenSource();
        _rssiChannel = rssiChannel;
    }

    public Task Start()
    {
        _cancellationTokenSource?.Cancel();
        _cancellationTokenSource = new CancellationTokenSource();

        CancellationToken token = _cancellationTokenSource.Token;
        _clockSyncMonitor.Register(_timerId, _clockSynchroniser);
        _runningTasks = [MaintainConnectionAsync(token), WaitForDetectionsAsync(token), WaitForStatusAsync(token), SynchroniseClockAsync(token)];
        return Task.CompletedTask;
    }

    /// <summary>
    /// Keeps asking the LapRF for its time while connected. Each round asks a few times one after another; the synchroniser keeps
    /// the quickest round trip, as it was delayed least. The answer is a single clock reading, so the time the LapRF took to answer
    /// counts as round trip.
    /// </summary>
    private async Task SynchroniseClockAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                bool justConnected = false;
                if (IsConnected)
                {
                    for (int i = 0; i < _syncRequestsPerRound && IsConnected && !token.IsCancellationRequested; i++)
                    {
                        LapRFTime? time = await _protocol.TimeProtocol.RequestTimeAsync(_syncResponseTimeout, token).ConfigureAwait(false);
                        if (time is LapRFTime answer)
                        {
                            _clockSynchroniser.AddRoundTrip(answer.RequestSentUtcTime, answer.ResponseReceivedUtcTime, answer.RealTimeClockTime, answer.RealTimeClockTime);
                        }
                    }
                    justConnected = _clock.UtcNow - _connectedUtcTime < _initialSyncPeriod;
                }

                await Task.Delay(justConnected ? _initialSyncRoundInterval : _syncRoundInterval, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
                // Lost the connection mid request; MaintainConnectionAsync reconnects.
                try
                {
                    await Task.Delay(_syncRoundInterval, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }
        }
    }
    private async Task MaintainConnectionAsync(CancellationToken token)
    {
        await _commandHandler.MarkAsDisconnected(_timerId);
        while (!token.IsCancellationRequested)
        {
            try
            {
                await _communication.ConnectAsync(token).ConfigureAwait(false);
                // It may have restarted while disconnected, so nothing is mapped until its clock is seen to carry on (or not).
                _clockSynchroniser.ConnectionRestarted();
                _connectedUtcTime = _clock.UtcNow;
                IsConnected = true;
                await _commandHandler.MarkAsConnected(_timerId);

                //We must start the run task before we dispatch the connection established as data may be requested when the connection is established
                System.Runtime.CompilerServices.ConfiguredTaskAwaitable runTask = _protocol.RunAsync(token).ConfigureAwait(false);

                await runTask;
            }
            catch
            {
                //Connection failed or was lost - fall through to clean up and retry
            }

            if (IsConnected)
            {
                IsConnected = false;
                try
                {
                    await _commandHandler.MarkAsDisconnected(_timerId).ConfigureAwait(false);
                }
                catch
                {
                }
            }

            try
            {
                await _communication.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
            }

            try
            {
                await Task.Delay(500, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }
    private async Task WaitForDetectionsAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                Pass? nullablePassingRecord = await _protocol.PassingRecordProtocol.WaitForNextPassAsync(token).ConfigureAwait(false);

                if (nullablePassingRecord == null)
                {
                    continue;
                }

                Pass passingRecord = nullablePassingRecord.Value;

                ResolvedTime time = _clockSynchroniser.Resolve(passingRecord.RealTimeClockTime, passingRecord.ReceivedUtcTime);
                _clockSyncMonitor.RecordPass(_timerId, passingRecord.LaneId, time, passingRecord.ReceivedUtcTime);
                await _detectionCommandHandler.Trigger(Guid.NewGuid(), _timerId, passingRecord.LaneId, passingRecord.RealTimeClockTime, time.ClockEpoch, time.UtcTime, time.Uncertainty).ConfigureAwait(false);
            }
            catch
            {

            }
        }
    }
    private async Task WaitForStatusAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                ReceivedSignalStrengthIndicator? nullableStatus = await _protocol.StatusProtocol.WaitForNextReceivedSignalStrengthIndicatorAsync(token).ConfigureAwait(false);

                if (nullableStatus == null)
                {
                    continue;
                }

                ReceivedSignalStrengthIndicator status = nullableStatus.Value;        

                if (status.RealTimeClockTime is not ulong realTimeClockTime)
                {
                    _rssiChannel.AppendRssi(_timerId, status.LaneId, status.Level, null, null, status.ReceivedUtcTime);
                    continue;
                }

                // The status record's timestamp is the LapRF's clock as it sent it: a one way sample.
                _clockSynchroniser.AddOneWay(realTimeClockTime, status.ReceivedUtcTime);
                ResolvedTime time = _clockSynchroniser.Resolve(realTimeClockTime, status.ReceivedUtcTime);
                _rssiChannel.AppendRssi(_timerId, status.LaneId, status.Level, realTimeClockTime, time.ClockEpoch, time.UtcTime);

            }
            catch
            {

            }
        }
    }
    public async Task<IEnumerable<LapRFLaneConfiguration>> GetLaneConfigurations(IEnumerable<byte> lanes)
    {
        if (!IsConnected)
        {
            return Enumerable.Empty<LapRFLaneConfiguration>();
        }

        IEnumerable<RFSetup> rfSetups = await _protocol.RadioFrequencySetupProtocol.GetSetupAsync(lanes, CancellationToken.None).ConfigureAwait(false);

        List<LapRFLaneConfiguration> channels = [];

        foreach (RFSetup setup in rfSetups)
        {
            if (setup.Frequency == null)
            {
                continue;
            }

            channels.Add(new LapRFLaneConfiguration(setup.LaneId, (byte)(setup.Band ?? 0), setup.Frequency ?? 0, setup.IsEnabled, setup.Attenuation ?? 0, setup.Threshold ?? 0));
        }

        return channels;
    }
    public Task<IEnumerable<LapRFLaneConfiguration>> GetLaneConfigurations(params byte[] lanes) => GetLaneConfigurations(lanes.AsEnumerable<byte>());
    public Task<IEnumerable<LapRFLaneConfiguration>> GetAllLaneConfigurations() => GetLaneConfigurations([0, 1, 2, 3, 4, 5, 6, 7]);
    public async Task SetLaneStatus(byte Lane, bool isEnabled)
    {
        if (!IsConnected)
        {
            return;
        }

        await _protocol.RadioFrequencySetupProtocol.SetupLane(Lane, isEnabled: isEnabled).ConfigureAwait(false);
    }
    public async Task SetLaneRadioFrequency(byte Lane, byte? bandId, int frequencyInMhz)
    {
        if (!IsConnected)
        {
            return;
        }

        await _protocol.RadioFrequencySetupProtocol.SetupLane(Lane, band: bandId, frequencyInMHz: (ushort)frequencyInMhz).ConfigureAwait(false);
    }
    public async Task SetLaneThreshold(byte lane, float threshold)
    {
        if (!IsConnected)
        {
            return;
        }

        await _protocol.RadioFrequencySetupProtocol.SetupLane(lane, threshold: threshold).ConfigureAwait(false);
    }
    public async Task SetLaneGain(byte lane, ushort gain)
    {
        if (!IsConnected)
        {
            return;
        }

        await _protocol.RadioFrequencySetupProtocol.SetupLane(lane, attenuation: gain).ConfigureAwait(false);
    }
    public async Task SetupLane(LapRFLaneConfiguration configuration)
    {
        if (!IsConnected)
        {
            return;
        }
        await _protocol.RadioFrequencySetupProtocol.SetupLane(configuration.Lane, isEnabled: configuration.IsEnabled, frequencyInMHz: (ushort?)configuration.FrequencyInMhz, attenuation: configuration.Gain, threshold: configuration.Threshold).ConfigureAwait(false);
    }
    public Task Stop()
    {
        _cancellationTokenSource?.Cancel();
        _clockSyncMonitor.Unregister(_timerId, _clockSynchroniser);

        return Task.WhenAll(_runningTasks);
    }
}
