using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.ImmersionRC.Abstractions;
using NaeTime.Query.Abstractions;
using System.Net;

namespace NaeTime.Hardware.ImmersionRC;

/// <summary>
/// Keeps connections to the LapRFs the active session uses (the ones on its track), and only to those.
/// </summary>
internal class LapRFManager : BackgroundService
{
    // The projections can be a moment behind the events that say the session's timers changed, so the connections are also
    // brought back in line with the active session every so often.
    private static readonly TimeSpan _reconcileInterval = TimeSpan.FromSeconds(5);

    private readonly ILapRFConnectionFactory _connectionFactory;
    private readonly IHardwareQueryHandler _hardwareQueryHandler;
    private readonly ISessionQueryHandler _sessionQueryHandler;
    private readonly ITrackQueryHandler _trackQueryHandler;
    private readonly IImmersionRCLapRFCommandHandler _commandHandler;
    private readonly ILapRFConnectionProvider _connectionProvider;
    private readonly IEventChannel _eventChannel;
    private readonly ILogger<LapRFManager> _logger;

    // The fields below are only used while holding the lock.
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Dictionary<Guid, ILapRFConnection> _lapRFConnections = new();
    // Timers whose connection couldn't be started and has been logged, so retrying doesn't log the same failure every time.
    private readonly HashSet<Guid> _reportedFailures = new();

    public LapRFManager(ILapRFConnectionFactory connectionFactory, IHardwareQueryHandler hardwareQueryHandler, ISessionQueryHandler sessionQueryHandler, ITrackQueryHandler trackQueryHandler, IImmersionRCLapRFCommandHandler commandHandler, ILapRFConnectionProvider connectionProvider, IEventChannel eventChannel, ILogger<LapRFManager> logger)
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
            _eventChannel.On<ImmersionRCLapRFInterfaceConfigured>(e => RunSafelyAsync(() => HandleLapRFConfigured(e), "reconfigure a LapRF connection", stoppingToken), stoppingToken),
            _eventChannel.On<SessionActivated>(_ => RunSafelyAsync(Reconcile, "update the LapRF connections", stoppingToken), stoppingToken),
            _eventChannel.On<SessionDeactivated>(_ => RunSafelyAsync(Reconcile, "update the LapRF connections", stoppingToken), stoppingToken),
            _eventChannel.On<SessionTrackChanged>(_ => RunSafelyAsync(Reconcile, "update the LapRF connections", stoppingToken), stoppingToken),
            _eventChannel.On<TrackTimersChanged>(_ => RunSafelyAsync(Reconcile, "update the LapRF connections", stoppingToken), stoppingToken));

        await RunSafelyAsync(Reconcile, "update the LapRF connections", stoppingToken);
        await RunSafelyAsync(MarkUnconnectedAsDisconnected, "reset the connection state of unused LapRFs", stoppingToken);

        using PeriodicTimer timer = new(_reconcileInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunSafelyAsync(Reconcile, "update the LapRF connections", stoppingToken);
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
    /// Connects to the LapRFs the active session uses that aren't connected yet, and disconnects from the rest.
    /// </summary>
    private async Task Reconcile()
    {
        await _lock.WaitAsync();
        try
        {
            IReadOnlySet<Guid> timersInUse = await _sessionQueryHandler.GetActiveSessionTimerIds(_trackQueryHandler);

            foreach (Guid timerId in _lapRFConnections.Keys.Where(x => !timersInUse.Contains(x)).ToList())
            {
                await Disconnect(timerId);
            }

            IEnumerable<Query.Abstractions.Models.ImmersionRCLapRF> devices = await _hardwareQueryHandler.GetAllImmersionRCLapRFs();

            foreach (Query.Abstractions.Models.ImmersionRCLapRF device in devices)
            {
                if (!timersInUse.Contains(device.Id) || _lapRFConnections.ContainsKey(device.Id))
                {
                    continue;
                }

                try
                {
                    ILapRFConnection connection = device switch
                    {
                        Query.Abstractions.Models.Ethernet8ChannelImmersionRCLapRF ethernetDevice => _connectionFactory.CreateEthernetConnection(device.Id, IPAddress.Parse(ethernetDevice.IPAddress), ethernetDevice.Port),
                        _ => throw new NotSupportedException($"LapRF device type {device.GetType().FullName} is not supported.")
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
    /// A connection resets its LapRF's connected state when it starts, so a LapRF that isn't connected to could still be marked as
    /// connected from the last run.
    /// </summary>
    private async Task MarkUnconnectedAsDisconnected()
    {
        await _lock.WaitAsync();
        try
        {
            IEnumerable<Query.Abstractions.Models.ImmersionRCLapRF> devices = await _hardwareQueryHandler.GetAllImmersionRCLapRFs();

            foreach (Query.Abstractions.Models.ImmersionRCLapRF device in devices.Where(x => !_lapRFConnections.ContainsKey(x.Id)))
            {
                await _commandHandler.MarkAsDisconnected(device.Id);
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task HandleLapRFConfigured(ImmersionRCLapRFInterfaceConfigured e)
    {
        if (!IPAddress.TryParse(e.IPAddress, out IPAddress? address))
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

            await Connect(e.Id, _connectionFactory.CreateEthernetConnection(e.Id, address, e.Port));
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Only call while holding <see cref="_lock"/>.</summary>
    private async Task Connect(Guid timerId, ILapRFConnection connection)
    {
        _connectionProvider.SetLapRFConnection(timerId, connection);
        _lapRFConnections[timerId] = connection;
        _reportedFailures.Remove(timerId);

        await connection.Start();
    }

    /// <summary>Only call while holding <see cref="_lock"/>.</summary>
    private async Task Disconnect(Guid timerId)
    {
        if (!_lapRFConnections.Remove(timerId, out ILapRFConnection? connection))
        {
            return;
        }

        _connectionProvider.RemoveLapRFConnection(timerId);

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
