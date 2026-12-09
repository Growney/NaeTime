using NaeTime.Command.Abstractions;
using NaeTime.Hardware.Abstractions;
using NaeTime.Hardware.Node.Esp32.Abstractions;

namespace NaeTime.Hardware.Node.Esp32;
internal class NodeConnection : INodeConnection
{
    private static readonly byte[] allLanes = [0, 1, 2, 3, 4, 5, 6, 7];

    private readonly INodeCommunication _communication;
    private readonly INodeProtocol _protocol;
    private readonly IReferenceClock _clock;
    private readonly ClockSyncMonitor _clockSyncMonitor;
    private readonly IDetectionCommandHandler _detectionCommandHandler;
    private readonly INaeTimeNodeCommandHandler _commandHandler;
    private readonly IRssiChannel _rssiChannel;
    private readonly Guid _timerId;

    // Clock synchronisation: a few round trips a second, more often just after connecting so the clock is synchronised quickly.
    private const int _syncRequestsPerRound = 3;
    private static readonly TimeSpan _syncRoundInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan _initialSyncRoundInterval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan _initialSyncPeriod = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan _syncResponseTimeout = TimeSpan.FromMilliseconds(250);

    private readonly CancellationTokenSource _cancellationTokenSource;
    public bool IsConnected { get; private set; }
    private DateTime _connectedUtcTime;

    private Task[] _runningTasks =[];

    public NodeConnection(Guid timerId, IReferenceClock clock, ClockSyncMonitor clockSyncMonitor, INodeCommunication communication, INodeProtocol protocol, IDetectionCommandHandler detectionCommandHandler, INaeTimeNodeCommandHandler commandHandler, IRssiChannel rssiChannel)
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
        _clockSyncMonitor.Register(_timerId, _protocol.TimingProtocol.ClockSynchroniser);

        CancellationToken token = _cancellationTokenSource.Token;
        _runningTasks = [MaintainConnectionAsync(token), WaitForRSSIAsync(token), WaitForPassAsync(token), WaitForPeakAsync(token), WaitForDetectionStatusAsync(token), SynchroniseClockAsync(token)];
        return Task.CompletedTask;
    }

    /// <summary>
    /// Keeps asking the node for its clock while connected. Each round sends a few requests one after another; the synchroniser keeps
    /// the quickest round trip, as it was delayed least.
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
                        await _protocol.TimingProtocol.SynchroniseClockAsync(_syncResponseTimeout, token).ConfigureAwait(false);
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
        //Reset any connected state persisted from a previous run - the device isn't connected until we connect to it
        try
        {
            await _commandHandler.MarkAsDisconnected(_timerId).ConfigureAwait(false);
        }
        catch
        {
        }

        while (!token.IsCancellationRequested)
        {
            try
            {
                await _communication.ConnectAsync(token).ConfigureAwait(false);
                _connectedUtcTime = _clock.UtcNow;
                IsConnected = true;
                await _commandHandler.MarkAsConnected(_timerId).ConfigureAwait(false);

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
                await Task.Delay(1000, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private async Task WaitForRSSIAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                ReceivedSignalStrengthIndicator? rssi = await _protocol.TimingProtocol.WaitForNextReceivedSignalStrengthIndicatorAsync(token).ConfigureAwait(false);

                if (rssi == null)
                {
                    continue;
                }

                ReceivedSignalStrengthIndicator status = rssi.Value;

                ResolvedTime time = _protocol.TimingProtocol.ClockSynchroniser.Resolve(status.RealTimeClockTime, status.ReceivedUtcTime, status.BootId);
                _rssiChannel.AppendRssi(_timerId, status.Lane, status.Level, status.RealTimeClockTime, time.ClockEpoch, time.UtcTime);
            }
            catch
            {

            }
        }
    }

    private async Task WaitForPassAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                Pass? passingRecord = await _protocol.TimingProtocol.WaitForNextPassAsync(token).ConfigureAwait(false);
                if (passingRecord is null)
                {
                    continue;
                }

                ResolvedTime time = _protocol.TimingProtocol.ClockSynchroniser.Resolve(passingRecord.Time, passingRecord.ReceivedUtcTime, passingRecord.BootId);
                _clockSyncMonitor.RecordPass(_timerId, passingRecord.Lane, time, passingRecord.ReceivedUtcTime);
                await _detectionCommandHandler.Trigger(Guid.NewGuid(), _timerId, passingRecord.Lane, passingRecord.Time, time.ClockEpoch, time.UtcTime, time.Uncertainty).ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }
    private async Task WaitForPeakAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                NodePeak? peak = await _protocol.TimingProtocol.WaitForNextPeakAsync(token).ConfigureAwait(false);
                if (peak is null)
                {
                    continue;
                }

                ResolvedTime time = _protocol.TimingProtocol.ClockSynchroniser.Resolve(peak.PassTime, peak.ReceivedUtcTime, peak.BootId);
                TimeSpan duration = TimeSpan.FromMicroseconds(peak.EndTime > peak.StartTime ? peak.EndTime - peak.StartTime : 0);
                _rssiChannel.AppendLanePeak(new LanePeak(_timerId, peak.Lane, (LanePeakVerdict)peak.Verdict, time.UtcTime, duration, peak.Peak, peak.Floor, peak.Typical, peak.PassTime, time.ClockEpoch));
            }
            catch
            {
            }
        }
    }

    private async Task WaitForDetectionStatusAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                NodeLaneDetectionStatus status = await _protocol.TimingProtocol.WaitForNextDetectionStatusAsync(token).ConfigureAwait(false);
                if (status.ReceivedUtcTime == default)
                {
                    // Nothing dequeued (cancelled)
                    continue;
                }

                LaneActivity activity = status.Activity <= (byte)LaneActivity.Passing ? (LaneActivity)status.Activity : LaneActivity.Empty;
                ResolvedTime time = _protocol.TimingProtocol.ClockSynchroniser.Resolve(status.Time, status.ReceivedUtcTime, status.BootId);
                _rssiChannel.AppendLaneDetection(new LaneDetectionState(_timerId, status.Lane, activity,
                    IsLearning: (status.Flags & 0x01) != 0,
                    IsManual: (status.Flags & 0x02) != 0,
                    IsTesting: (status.Flags & 0x04) != 0,
                    status.Empty, status.Floor, status.Noise, status.Movement, status.Typical, status.Entry, status.Exit, status.Peak,
                    status.Time, time.ClockEpoch, time.UtcTime));
            }
            catch
            {
            }
        }
    }

    public ValueTask<bool> SetLaneDetection(byte lane, NodeDetectionSettings settings)
    {
        if (!IsConnected)
        {
            return ValueTask.FromResult(false);
        }
        return _protocol.ConfigurationProtocol.SetLaneDetection(lane, settings);
    }

    public ValueTask<bool> ResetLaneDetection(byte lane)
    {
        if (!IsConnected)
        {
            return ValueTask.FromResult(false);
        }
        return _protocol.ConfigurationProtocol.ResetLaneDetection(lane);
    }

    public async Task<IReadOnlyList<NaeTimeNodeLaneDetection>?> GetLaneDetections()
    {
        if (!IsConnected)
        {
            return null;
        }
        return await _protocol.ConfigurationProtocol.GetLaneDetection(allLanes, NodeProbe.ModuleConfigurationTimeout).ConfigureAwait(false);
    }

    public ValueTask<bool> SetLaneRadioFrequency(byte Lane,byte? bandId, int frequencyInMhz)
    {
        if (!IsConnected)
        {
            return ValueTask.FromResult(false);
        }

        return _protocol.ConfigurationProtocol.SetLaneFrequency(Lane, bandId,(ushort)frequencyInMhz);
    }

    public ValueTask<bool> SetLaneEntryThreshold(byte Lane, ushort threshold)
    {
        if (!IsConnected)
        {
            return ValueTask.FromResult(false);
        }

        return _protocol.ConfigurationProtocol.SetEntryThreshold(Lane, threshold);
    }

    public ValueTask<bool> SetLaneExitThreshold(byte Lane, ushort threshold)
    {
        if (!IsConnected)
        {
            return ValueTask.FromResult(false);
        }

        return _protocol.ConfigurationProtocol.SetExitThreshold(Lane, threshold);
    }

    public ValueTask<bool> SetLaneEnabled(byte Lane, bool isEnabled)
    {
        if (!IsConnected)
        {
            return ValueTask.FromResult(false);
        }
        return _protocol.ConfigurationProtocol.SetLaneEnabled(Lane, isEnabled);
    }

    public ValueTask<bool> SetLanePassColour(byte Lane, byte red, byte green, byte blue, ushort flashDurationMs)
    {
        if (!IsConnected)
        {
            return ValueTask.FromResult(false);
        }
        return _protocol.ConfigurationProtocol.SetLanePassColour(Lane, red, green, blue, flashDurationMs);
    }

    public ValueTask<bool> SetAdcAttenuation(byte attenuation)
    {
        if (!IsConnected)
        {
            return ValueTask.FromResult(false);
        }
        return _protocol.ConfigurationProtocol.SetAdcAttenuation(attenuation);
    }

    public async Task<NaeTimeNodeConfiguration?> GetNodeConfiguration()
    {
        if (!IsConnected)
        {
            return null;
        }

        return await _protocol.ConfigurationProtocol.GetNodeConfiguration().ConfigureAwait(false);
    }

    public async Task<NaeTimeNodeModuleConfiguration?> GetModuleConfiguration()
    {
        if (!IsConnected)
        {
            return null;
        }

        return await _protocol.ConfigurationProtocol.GetModuleConfiguration(NodeProbe.ModuleConfigurationTimeout).ConfigureAwait(false);
    }

    public Task Stop()
    {
        _cancellationTokenSource.Cancel();
        _clockSyncMonitor.Unregister(_timerId, _protocol.TimingProtocol.ClockSynchroniser);

        return Task.WhenAll(_runningTasks);
    }

    public async Task<IEnumerable<NaeTimeNodeLaneConfiguration>> GetAllLaneConfigurations()
    {
        if(!IsConnected)
        {
            return Enumerable.Empty<NaeTimeNodeLaneConfiguration>();
        }

        return await _protocol.ConfigurationProtocol.GetLaneConfiguration(allLanes).ConfigureAwait(false);

    }

    public async Task<IEnumerable<NaeTimeNodeLaneConfiguration>> GetLaneConfigurations(IEnumerable<byte> lanes)
    {
        if (!IsConnected)
        {
            return Enumerable.Empty<NaeTimeNodeLaneConfiguration>();
        }

        return await _protocol.ConfigurationProtocol.GetLaneConfiguration(lanes).ConfigureAwait(false);
    }

    public Task<IEnumerable<NaeTimeNodeLaneConfiguration>> GetLaneConfigurations(params byte[] lanes) => GetLaneConfigurations((IEnumerable<byte>)lanes);
}
