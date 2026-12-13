using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Hardware.Abstractions;
using NaeTime.Hardware.FPVGate.Abstractions;
using NaeTime.Hardware.FPVGate.Models;
using NaeTime.Hardware.FPVGate.Protocol;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace NaeTime.Hardware.FPVGate;

/// <summary>
/// A connection to an FPVGate through the RotorHazard interface in its firmware, which can't be changed. The gate is asked for its
/// info, its clock is asked for (which links it, so it sends passes) and its event stream is read for passes and RSSI. While the
/// stream is open the clock keeps being asked for, both to keep the gate linked and to map its clock onto the reference clock.
/// </summary>
internal sealed class FPVGateConnection : IFPVGateConnection
{
    private static readonly TimeSpan _reconnectDelay = TimeSpan.FromSeconds(3);
    // A linked gate sends RSSI 10-20 times a second, so a quiet stream means the gate (or the link to it) has gone.
    private static readonly TimeSpan _streamIdleTimeout = TimeSpan.FromSeconds(5);
    // The gate drops the link 15 seconds after its clock was last asked for. Asked for more often than the RotorHazard plugin's 5
    // seconds so the clock synchroniser has a sample in most of its 2 second buckets, and more often still just after connecting.
    private static readonly TimeSpan _clockInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan _initialClockInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan _initialSyncPeriod = TimeSpan.FromSeconds(10);
    // The gate's nodes follow its receiver (one for the RX5808, eight for the multi-pilot C5), which can be changed in its web page
    // without it restarting or closing the event stream, and nothing is sent when it is. So its info is read again every so often,
    // and straight away when its RSSI messages carry a different number of readings.
    private static readonly TimeSpan _nodeCountCheckInterval = TimeSpan.FromSeconds(10);

    private readonly Guid _timerId;
    private readonly string _address;
    private readonly FPVGateHttpApi _api;
    private readonly IReferenceClock _clock;
    private readonly ClockSyncMonitor _clockSyncMonitor;
    private readonly IDetectionCommandHandler _detectionCommandHandler;
    private readonly IFPVGateCommandHandler _commandHandler;
    private readonly IRssiChannel _rssiChannel;
    private readonly ILogger _logger;

    // The gate has no boot id, so a restart is spotted from its clock going back
    private readonly ClockSynchroniser _clockSynchroniser = new(hasExplicitEpochs: false);
    // Recording a pass waits for the event store, so it's done away from the stream, which would otherwise fall behind
    private readonly Channel<ReceivedPass> _passes = Channel.CreateUnbounded<ReceivedPass>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
    private readonly bool[] _laneDisabled = new bool[byte.MaxValue + 1];
    private readonly Channel<bool> _nodeCountCheckRequests = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    private readonly record struct ReceivedPass(byte Lane, ulong HardwareTime, DateTime ReceivedUtcTime);

    private CancellationTokenSource? _cancellationTokenSource;
    private Task[] _runningTasks = [];
    private volatile FPVGateInfo? _info;
    private volatile bool _isConnected;
    private DateTime _connectedUtcTime;
    // How many nodes the gate had when its lanes were last read, so a change can be spotted
    private volatile int _knownNodeCount;
    // How many readings the gate's RSSI messages carry; only used while reading the event stream
    private int _rssiLevelCount;

    public FPVGateConnection(Guid timerId, string host, ushort port, IReferenceClock clock, ClockSyncMonitor clockSyncMonitor, IDetectionCommandHandler detectionCommandHandler,
        IFPVGateCommandHandler commandHandler, IRssiChannel rssiChannel, ILogger<FPVGateConnection> logger)
    {
        _timerId = timerId;
        _address = $"{host}:{port}";
        _api = new FPVGateHttpApi(host, port);
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _clockSyncMonitor = clockSyncMonitor ?? throw new ArgumentNullException(nameof(clockSyncMonitor));
        _detectionCommandHandler = detectionCommandHandler ?? throw new ArgumentNullException(nameof(detectionCommandHandler));
        _commandHandler = commandHandler ?? throw new ArgumentNullException(nameof(commandHandler));
        _rssiChannel = rssiChannel ?? throw new ArgumentNullException(nameof(rssiChannel));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public bool IsConnected => _isConnected;

    public FPVGateInfo? Info => _info;

    public void SetLaneEnabled(byte lane, bool isEnabled) => Volatile.Write(ref _laneDisabled[lane], !isEnabled);

    public bool IsLaneEnabled(byte lane) => !Volatile.Read(ref _laneDisabled[lane]);

    public Task Start()
    {
        _cancellationTokenSource?.Cancel();
        _cancellationTokenSource = new CancellationTokenSource();

        CancellationToken token = _cancellationTokenSource.Token;
        _clockSyncMonitor.Register(_timerId, _clockSynchroniser);
        _runningTasks = [MaintainConnectionAsync(token), SynchroniseClockAsync(token), RecordPassesAsync(token), WatchNodeCountAsync(token)];
        return Task.CompletedTask;
    }

    public async Task Stop()
    {
        _cancellationTokenSource?.Cancel();
        _clockSyncMonitor.Unregister(_timerId, _clockSynchroniser);

        try
        {
            await Task.WhenAll(_runningTasks).ConfigureAwait(false);
        }
        finally
        {
            _api.Dispose();
        }
    }

    public async Task<FPVGateInfo?> ReadInfoAsync(CancellationToken token = default)
    {
        try
        {
            FPVGateInfo info = await _api.GetInfoAsync(token).ConfigureAwait(false);
            _info = info;
            return info;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
        {
            _logger.LogDebug(ex, "FPVGate {Address} didn't answer for its info", _address);
            return null;
        }
    }

    public async Task<FPVGateNode?> SetNodeAsync(byte lane, int? frequencyInMHz, byte? entryThreshold, byte? exitThreshold, CancellationToken token = default)
    {
        try
        {
            FPVGateNode stored = await _api.SetNodeAsync(lane, frequencyInMHz, entryThreshold, exitThreshold, token).ConfigureAwait(false);
            if (_info is FPVGateInfo info)
            {
                _info = info.WithNode(lane, stored);
            }
            return stored;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "FPVGate {Address} didn't take the settings for node {Node}", _address, lane + 1);
            return null;
        }
    }

    private async Task MaintainConnectionAsync(CancellationToken token)
    {
        await MarkAsDisconnected().ConfigureAwait(false);

        bool failureLogged = false;
        while (!token.IsCancellationRequested)
        {
            try
            {
                FPVGateInfo info = await _api.GetInfoAsync(token).ConfigureAwait(false);
                _info = info;

                // It may have restarted while disconnected, so nothing is mapped until its clock is seen to carry on (or not).
                _clockSynchroniser.ConnectionRestarted();
                // Asking for the clock links the gate, so it sends passes on the stream
                await SampleClockAsync(token).ConfigureAwait(false);

                using HttpResponseMessage response = await _api.OpenEventsAsync(info.ApiVersion, token).ConfigureAwait(false);
                await using Stream stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);

                _connectedUtcTime = _clock.UtcNow;
                // Connecting reads the gate's lanes again (see MarkAsConnected), so this is what they're read as
                _knownNodeCount = info.Nodes.Count;
                _rssiLevelCount = 0;
                _isConnected = true;
                failureLogged = false;
                _logger.LogInformation("FPVGate {Address} connected: firmware {Version}, {Nodes} node(s)", _address, info.FirmwareVersion ?? "unknown", info.Nodes.Count);
                await MarkAsConnected().ConfigureAwait(false);

                await ReadEventsAsync(stream, token).ConfigureAwait(false);
                _logger.LogInformation("FPVGate {Address} closed its event stream", _address);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                if (_isConnected || !failureLogged)
                {
                    _logger.LogWarning("FPVGate {Address} {State}: {Reason}", _address, _isConnected ? "disconnected" : "couldn't be connected to", ex.Message);
                    failureLogged = true;
                }
            }

            if (_isConnected)
            {
                _isConnected = false;
                await MarkAsDisconnected().ConfigureAwait(false);
            }

            try
            {
                await Task.Delay(_reconnectDelay, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private async Task MarkAsConnected()
    {
        try
        {
            await _commandHandler.MarkAsConnected(_timerId).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Couldn't record FPVGate {Address} as connected", _address);
        }
    }

    private async Task MarkAsDisconnected()
    {
        try
        {
            await _commandHandler.MarkAsDisconnected(_timerId).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Couldn't record FPVGate {Address} as disconnected", _address);
        }
    }

    /// <summary>Reads the event stream until the gate closes it.</summary>
    /// <exception cref="TimeoutException">The gate stopped sending.</exception>
    private async Task ReadEventsAsync(Stream stream, CancellationToken token)
    {
        using StreamReader reader = new(stream, Encoding.UTF8);
        using CancellationTokenSource idle = CancellationTokenSource.CreateLinkedTokenSource(token);
        ServerSentEventParser parser = new();

        while (true)
        {
            idle.CancelAfter(_streamIdleTimeout);
            string? line;
            try
            {
                line = await reader.ReadLineAsync(idle.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new TimeoutException($"nothing was received for {_streamIdleTimeout.TotalSeconds:0} seconds");
            }

            if (line is null)
            {
                return;
            }

            if (parser.AddLine(line) is ServerSentEvent message)
            {
                HandleEvent(message, _clock.UtcNow);
            }
        }
    }

    private void HandleEvent(ServerSentEvent message, DateTime receivedUtcTime)
    {
        try
        {
            switch (message.Event)
            {
                case "rhPass":
                    if (FPVGateMessages.ParsePass(message.Data) is FPVGatePass pass && IsLaneEnabled(pass.Lane))
                    {
                        _passes.Writer.TryWrite(new ReceivedPass(pass.Lane, pass.HardwareTime, receivedUtcTime));
                    }
                    break;
                case "rhRssi":
                    if (FPVGateMessages.ParseRssi(message.Data) is FPVGateRssi rssi)
                    {
                        AppendRssi(rssi, receivedUtcTime);
                    }
                    break;
            }
        }
        catch (JsonException ex)
        {
            _logger.LogDebug(ex, "FPVGate {Address} sent a {Event} that couldn't be read: {Data}", _address, message.Event, message.Data);
        }
    }

    private void AppendRssi(FPVGateRssi rssi, DateTime receivedUtcTime)
    {
        // A different number of readings means the gate's receiver was changed. Only a change is looked for, not a difference from its
        // node count, so a gate that always sends a different number isn't checked every message.
        if (rssi.Levels.Length != _rssiLevelCount)
        {
            if (_rssiLevelCount != 0)
            {
                _nodeCountCheckRequests.Writer.TryWrite(true);
            }
            _rssiLevelCount = rssi.Levels.Length;
        }

        // The multi-pilot gate says when its readings were taken, which is a one way sample of its clock
        if (rssi.HardwareTime is ulong messageTime)
        {
            _clockSynchroniser.AddOneWay(messageTime, receivedUtcTime);
        }

        for (int i = 0; i < rssi.Levels.Length; i++)
        {
            byte lane = (byte)i;
            if (!IsLaneEnabled(lane))
            {
                continue;
            }

            if (rssi.ReadingTime(i) is ulong readingTime)
            {
                ResolvedTime time = _clockSynchroniser.Resolve(readingTime, receivedUtcTime);
                _rssiChannel.AppendRssi(_timerId, lane, rssi.Levels[i], readingTime, time.ClockEpoch, time.UtcTime);
            }
            else
            {
                _rssiChannel.AppendRssi(_timerId, lane, rssi.Levels[i], null, null, receivedUtcTime);
            }
        }
    }

    private async Task RecordPassesAsync(CancellationToken token)
    {
        try
        {
            await foreach (ReceivedPass pass in _passes.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                try
                {
                    ResolvedTime time = _clockSynchroniser.Resolve(pass.HardwareTime, pass.ReceivedUtcTime);
                    _clockSyncMonitor.RecordPass(_timerId, pass.Lane, time, pass.ReceivedUtcTime);
                    await _detectionCommandHandler.Trigger(Guid.NewGuid(), _timerId, pass.Lane, pass.HardwareTime, time.ClockEpoch, time.UtcTime, time.Uncertainty).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Couldn't record a pass on FPVGate {Address} node {Node}", _address, pass.Lane + 1);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// Keeps asking for the gate's clock while connected. The synchroniser keeps the quickest round trips, as they were delayed least.
    /// The answer is a single reading, so the time the gate took to answer counts as round trip.
    /// </summary>
    private async Task SynchroniseClockAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                if (_isConnected)
                {
                    await SampleClockAsync(token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // A gate that's gone is noticed by its event stream going quiet
                _logger.LogDebug(ex, "FPVGate {Address} didn't answer for its clock", _address);
            }

            bool justConnected = _isConnected && _clock.UtcNow - _connectedUtcTime < _initialSyncPeriod;
            try
            {
                await Task.Delay(justConnected ? _initialClockInterval : _clockInterval, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Reads the gate's info again while connected, and has its lanes read again if it has a different number of nodes.
    /// </summary>
    private async Task WatchNodeCountAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await WaitForNodeCountCheckAsync(token).ConfigureAwait(false);
                if (_isConnected)
                {
                    await CheckNodeCountAsync(token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // A gate that's gone is noticed by its event stream going quiet
                _logger.LogDebug(ex, "FPVGate {Address} didn't answer for its info", _address);
            }
        }
    }

    /// <summary>Waits until it's time to check again, or a check is asked for.</summary>
    private async Task WaitForNodeCountCheckAsync(CancellationToken token)
    {
        using CancellationTokenSource wait = CancellationTokenSource.CreateLinkedTokenSource(token);
        wait.CancelAfter(_nodeCountCheckInterval);
        try
        {
            await _nodeCountCheckRequests.Reader.ReadAsync(wait.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
        }
    }

    private async Task CheckNodeCountAsync(CancellationToken token)
    {
        FPVGateInfo info = await _api.GetInfoAsync(token).ConfigureAwait(false);
        _info = info;

        int previous = _knownNodeCount;
        if (info.Nodes.Count == previous)
        {
            return;
        }

        _logger.LogInformation("FPVGate {Address} now has {Nodes} node(s), it had {Previous}", _address, info.Nodes.Count, previous);
        try
        {
            // Reads the gate's lanes again: how many it has, and what each of them has
            await _commandHandler.MarkConfigurationUnconfirmed(_timerId).ConfigureAwait(false);
            _knownNodeCount = info.Nodes.Count;
        }
        catch (Exception ex)
        {
            // Tried again at the next check, as the count still differs
            _logger.LogError(ex, "Couldn't have FPVGate {Address}'s lanes read again", _address);
        }
    }

    private async Task SampleClockAsync(CancellationToken token)
    {
        FPVGateClockReading reading = await _api.GetClockAsync(() => _clock.UtcNow, token).ConfigureAwait(false);
        _clockSynchroniser.AddRoundTrip(reading.RequestSentUtcTime, reading.ResponseReceivedUtcTime, reading.HardwareTime, reading.HardwareTime);
    }
}
