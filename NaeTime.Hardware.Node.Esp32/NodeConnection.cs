using NaeTime.Command.Abstractions;
using NaeTime.Hardware.Abstractions;
using NaeTime.Hardware.Node.Esp32.Abstractions;

namespace NaeTime.Hardware.Node.Esp32;
internal class NodeConnection : INodeConnection
{
    private static readonly byte[] allLanes = [0, 1, 2, 3, 4, 5, 6, 7];

    private readonly INodeCommunication _communication;
    private readonly INodeProtocol _protocol;
    private readonly ISoftwareTimer _softwareTimer;
    private readonly IDetectionCommandHandler _detectionCommandHandler;
    private readonly INaeTimeNodeCommandHandler _commandHandler;
    private readonly IRssiChannel _rssiChannel;
    private readonly Guid _timerId;

    private readonly CancellationTokenSource _cancellationTokenSource;
    public bool IsConnected { get; private set; }

    private Task[] _runningTasks =[];

    private readonly string _rssiStream;

    public NodeConnection(Guid timerId, ISoftwareTimer softwareTimer, INodeCommunication communication, INodeProtocol protocol, IDetectionCommandHandler detectionCommandHandler, INaeTimeNodeCommandHandler commandHandler, IRssiChannel rssiChannel)
    {
        _timerId = timerId;

        _rssiStream = $"NaeTime-Node-{_timerId}-Rssi";

        _softwareTimer = softwareTimer ?? throw new ArgumentNullException(nameof(softwareTimer));
        _communication = communication ?? throw new ArgumentNullException(nameof(communication));
        _protocol = protocol ?? throw new ArgumentNullException(nameof(protocol));
        _detectionCommandHandler = detectionCommandHandler ?? throw new ArgumentNullException(nameof(detectionCommandHandler));
        _commandHandler = commandHandler ?? throw new ArgumentNullException(nameof(commandHandler));

        _cancellationTokenSource = new CancellationTokenSource();
        _rssiChannel = rssiChannel;
    }
    public Task Start()
    {

        CancellationToken token = _cancellationTokenSource.Token;
        _runningTasks = [MaintainConnectionAsync(token), WaitForRSSIAsync(token), WaitForPassAsync(token)];
        return Task.CompletedTask;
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

                _rssiChannel.AppendRssi(_timerId, status.Lane, status.Level, _softwareTimer.ElapsedMilliseconds, status.RealTimeClockTime, status.UtcTime);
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

                await _detectionCommandHandler.Trigger(Guid.NewGuid(), _timerId, passingRecord.Lane, passingRecord.Time, _softwareTimer.ElapsedMilliseconds, DateTime.UtcNow).ConfigureAwait(false);
            }
            catch
            {
            }
        }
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
