using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.Node.Esp32.Abstractions;
using NaeTime.Query.Abstractions;

namespace NaeTime.Hardware.Node.Esp32;

/// <summary>
/// Keeps connections to the nodes the active session uses (the ones on its track), and only to those.
/// </summary>
internal class NodeManager : BackgroundService
{
    // The projections can be a moment behind the events that say the session's timers changed, so the connections are also
    // brought back in line with the active session every so often.
    private static readonly TimeSpan _reconcileInterval = TimeSpan.FromSeconds(5);

    private readonly INodeConnectionFactory _connectionFactory;
    private readonly IHardwareQueryHandler _hardwareQueryHandler;
    private readonly ISessionQueryHandler _sessionQueryHandler;
    private readonly ITrackQueryHandler _trackQueryHandler;
    private readonly INaeTimeNodeCommandHandler _commandHandler;
    private readonly INodeConnectionProvider _connectionProvider;
    private readonly IEventChannel _eventChannel;
    private readonly ILogger<NodeManager> _logger;

    // The fields below are only used while holding the lock.
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Dictionary<Guid, INodeConnection> _nodeConnections = new();
    // Timers whose connection couldn't be started and has been logged, so retrying doesn't log the same failure every time.
    private readonly HashSet<Guid> _reportedFailures = new();

    public NodeManager(INodeConnectionFactory connectionFactory, IHardwareQueryHandler hardwareQueryHandler, ISessionQueryHandler sessionQueryHandler, ITrackQueryHandler trackQueryHandler, INaeTimeNodeCommandHandler commandHandler, INodeConnectionProvider connectionProvider, IEventChannel eventChannel, ILogger<NodeManager> logger)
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
            _eventChannel.On<NaeTimeNodeInterfaceConfigured>(e => RunSafelyAsync(() => HandleNodeConfigured(e), "reconfigure a node connection", stoppingToken), stoppingToken),
            _eventChannel.On<SessionActivated>(_ => RunSafelyAsync(Reconcile, "update the node connections", stoppingToken), stoppingToken),
            _eventChannel.On<SessionDeactivated>(_ => RunSafelyAsync(Reconcile, "update the node connections", stoppingToken), stoppingToken),
            _eventChannel.On<SessionTrackChanged>(_ => RunSafelyAsync(Reconcile, "update the node connections", stoppingToken), stoppingToken),
            _eventChannel.On<TrackTimersChanged>(_ => RunSafelyAsync(Reconcile, "update the node connections", stoppingToken), stoppingToken));

        await RunSafelyAsync(Reconcile, "update the node connections", stoppingToken);
        await RunSafelyAsync(MarkUnconnectedAsDisconnected, "reset the connection state of unused nodes", stoppingToken);

        using PeriodicTimer timer = new(_reconcileInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunSafelyAsync(Reconcile, "update the node connections", stoppingToken);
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
    /// Connects to the nodes the active session uses that aren't connected yet, and disconnects from the rest.
    /// </summary>
    private async Task Reconcile()
    {
        await _lock.WaitAsync();
        try
        {
            IReadOnlySet<Guid> timersInUse = await _sessionQueryHandler.GetActiveSessionTimerIds(_trackQueryHandler);

            foreach (Guid timerId in _nodeConnections.Keys.Where(x => !timersInUse.Contains(x)).ToList())
            {
                await Disconnect(timerId);
            }

            IEnumerable<Query.Abstractions.Models.NaeTimeNode> devices = await _hardwareQueryHandler.GetAllNaeTimeNodes();

            foreach (Query.Abstractions.Models.NaeTimeNode device in devices)
            {
                if (!timersInUse.Contains(device.Id) || _nodeConnections.ContainsKey(device.Id))
                {
                    continue;
                }

                try
                {
                    INodeConnection connection = device switch
                    {
                        Query.Abstractions.Models.NetworkNaeTimeNode ethernetDevice => _connectionFactory.CreateTcpConnection(device.Id, ethernetDevice.Host, ethernetDevice.Port),
                        _ => throw new NotSupportedException($"NaeTime node device type {device.GetType().FullName} is not supported.")
                    };

                    await Connect(device.Id, connection);
                }
                catch (Exception ex)
                {
                    if (_reportedFailures.Add(device.Id))
                    {
                        _logger.LogError(ex, "Failed to start connection for {Id}", device.Id);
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
    /// A connection resets its node's connected state when it starts, so a node that isn't connected to could still be marked as
    /// connected from the last run.
    /// </summary>
    private async Task MarkUnconnectedAsDisconnected()
    {
        await _lock.WaitAsync();
        try
        {
            IEnumerable<Query.Abstractions.Models.NaeTimeNode> devices = await _hardwareQueryHandler.GetAllNaeTimeNodes();

            foreach (Query.Abstractions.Models.NaeTimeNode device in devices.Where(x => !_nodeConnections.ContainsKey(x.Id)))
            {
                await _commandHandler.MarkAsDisconnected(device.Id);
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task HandleNodeConfigured(NaeTimeNodeInterfaceConfigured e)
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

            await Connect(e.Id, _connectionFactory.CreateTcpConnection(e.Id, e.Host, e.Port));
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Only call while holding <see cref="_lock"/>.</summary>
    private async Task Connect(Guid timerId, INodeConnection connection)
    {
        _connectionProvider.SetNodeConnection(timerId, connection);
        _nodeConnections[timerId] = connection;
        _reportedFailures.Remove(timerId);

        await connection.Start();
    }

    /// <summary>Only call while holding <see cref="_lock"/>.</summary>
    private async Task Disconnect(Guid timerId)
    {
        if (!_nodeConnections.Remove(timerId, out INodeConnection? connection))
        {
            return;
        }

        _connectionProvider.RemoveNodeConnection(timerId);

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
