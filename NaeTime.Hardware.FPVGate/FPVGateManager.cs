using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.FPVGate.Abstractions;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Hardware.FPVGate;

/// <summary>
/// Keeps connections to the gates the active session uses (the ones on its track), and only to those.
/// </summary>
internal class FPVGateManager : BackgroundService
{
    // The projections can be a moment behind the events that say the session's timers changed, so the connections are also
    // brought back in line with the active session every so often.
    private static readonly TimeSpan _reconcileInterval = TimeSpan.FromSeconds(5);

    private readonly IFPVGateConnectionFactory _connectionFactory;
    private readonly IHardwareQueryHandler _hardwareQueryHandler;
    private readonly ISessionQueryHandler _sessionQueryHandler;
    private readonly ITrackQueryHandler _trackQueryHandler;
    private readonly IFPVGateCommandHandler _commandHandler;
    private readonly IFPVGateConnectionProvider _connectionProvider;
    private readonly IEventChannel _eventChannel;
    private readonly ILogger<FPVGateManager> _logger;

    // The fields below are only used while holding the lock.
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Dictionary<Guid, IFPVGateConnection> _connections = new();
    // Timers whose connection couldn't be started and has been logged, so retrying doesn't log the same failure every time.
    private readonly HashSet<Guid> _reportedFailures = new();

    public FPVGateManager(IFPVGateConnectionFactory connectionFactory, IHardwareQueryHandler hardwareQueryHandler, ISessionQueryHandler sessionQueryHandler, ITrackQueryHandler trackQueryHandler,
        IFPVGateCommandHandler commandHandler, IFPVGateConnectionProvider connectionProvider, IEventChannel eventChannel, ILogger<FPVGateManager> logger)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _hardwareQueryHandler = hardwareQueryHandler ?? throw new ArgumentNullException(nameof(hardwareQueryHandler));
        _sessionQueryHandler = sessionQueryHandler ?? throw new ArgumentNullException(nameof(sessionQueryHandler));
        _trackQueryHandler = trackQueryHandler ?? throw new ArgumentNullException(nameof(trackQueryHandler));
        _commandHandler = commandHandler ?? throw new ArgumentNullException(nameof(commandHandler));
        _connectionProvider = connectionProvider ?? throw new ArgumentNullException(nameof(connectionProvider));
        _eventChannel = eventChannel ?? throw new ArgumentNullException(nameof(eventChannel));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Subscribe before connecting so no change is missed in between.
        Task listening = Task.WhenAll(
            _eventChannel.On<FPVGateInterfaceConfigured>(e => RunSafelyAsync(() => HandleGateConfigured(e), "reconfigure an FPVGate connection", stoppingToken), stoppingToken),
            _eventChannel.On<SessionActivated>(_ => RunSafelyAsync(Reconcile, "update the FPVGate connections", stoppingToken), stoppingToken),
            _eventChannel.On<SessionDeactivated>(_ => RunSafelyAsync(Reconcile, "update the FPVGate connections", stoppingToken), stoppingToken),
            _eventChannel.On<SessionTrackChanged>(_ => RunSafelyAsync(Reconcile, "update the FPVGate connections", stoppingToken), stoppingToken),
            _eventChannel.On<TrackTimersChanged>(_ => RunSafelyAsync(Reconcile, "update the FPVGate connections", stoppingToken), stoppingToken));

        await RunSafelyAsync(Reconcile, "update the FPVGate connections", stoppingToken);
        await RunSafelyAsync(MarkUnconnectedAsDisconnected, "reset the connection state of unused FPVGates", stoppingToken);

        using PeriodicTimer timer = new(_reconcileInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunSafelyAsync(Reconcile, "update the FPVGate connections", stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
        }

        try
        {
            await listening;
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RunSafelyAsync(Func<Task> action, string description, CancellationToken stoppingToken)
    {
        try
        {
            await action();
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Failed to {Description}", description);
        }
    }

    /// <summary>
    /// Connects to the gates the active session uses that aren't connected yet, and disconnects from the rest.
    /// </summary>
    private async Task Reconcile()
    {
        await _lock.WaitAsync();
        try
        {
            IReadOnlySet<Guid> timersInUse = await _sessionQueryHandler.GetActiveSessionTimerIds(_trackQueryHandler);

            foreach (Guid timerId in _connections.Keys.Where(x => !timersInUse.Contains(x)).ToList())
            {
                await Disconnect(timerId);
            }

            foreach (NetworkFPVGate gate in await _hardwareQueryHandler.GetAllFPVGates())
            {
                if (!timersInUse.Contains(gate.Id) || _connections.ContainsKey(gate.Id))
                {
                    continue;
                }

                try
                {
                    await Connect(gate.Id, _connectionFactory.CreateNetworkConnection(gate.Id, gate.Host, gate.Port));
                }
                catch (Exception ex)
                {
                    if (_reportedFailures.Add(gate.Id))
                    {
                        _logger.LogError(ex, "Failed to start connection for {Id}", gate.Id);
                    }
                }
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// A connection resets its gate's connected state when it starts, so a gate that isn't connected to could still be marked as
    /// connected from the last run.
    /// </summary>
    private async Task MarkUnconnectedAsDisconnected()
    {
        await _lock.WaitAsync();
        try
        {
            foreach (NetworkFPVGate gate in (await _hardwareQueryHandler.GetAllFPVGates()).Where(x => !_connections.ContainsKey(x.Id)))
            {
                await _commandHandler.MarkAsDisconnected(gate.Id);
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task HandleGateConfigured(FPVGateInterfaceConfigured e)
    {
        // Host is an IP address or a domain name; it is resolved each time the connection is made
        if (string.IsNullOrWhiteSpace(e.Host))
        {
            return;
        }

        await _lock.WaitAsync();
        try
        {
            await Disconnect(e.Id);
            _reportedFailures.Remove(e.Id);

            // Only reconnect with the new settings if the active session uses it.
            IReadOnlySet<Guid> timersInUse = await _sessionQueryHandler.GetActiveSessionTimerIds(_trackQueryHandler);
            if (!timersInUse.Contains(e.Id))
            {
                return;
            }

            await Connect(e.Id, _connectionFactory.CreateNetworkConnection(e.Id, e.Host, e.Port));
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Only call while holding <see cref="_lock"/>.</summary>
    private async Task Connect(Guid timerId, IFPVGateConnection connection)
    {
        _connectionProvider.SetConnection(timerId, connection);
        _connections[timerId] = connection;
        _reportedFailures.Remove(timerId);

        await connection.Start();
    }

    /// <summary>Only call while holding <see cref="_lock"/>.</summary>
    private async Task Disconnect(Guid timerId)
    {
        if (!_connections.Remove(timerId, out IFPVGateConnection? connection))
        {
            return;
        }

        _connectionProvider.RemoveConnection(timerId);

        try
        {
            await connection.Stop();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to stop connection for {Id}", timerId);
        }
    }
}
