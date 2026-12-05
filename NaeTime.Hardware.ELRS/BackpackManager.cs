using ELRS.Backpack;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.ELRS.Abstractions;
using NaeTime.Query.Abstractions;
using System.Collections.Concurrent;

namespace NaeTime.Hardware.ELRS;

internal class BackpackManager : BackgroundService
{
    private readonly IBackpackConnectionFactory _connectionFactory;
    private readonly IHardwareQueryHandler _queryHandler;
    private readonly IBackpackConnectorProvider _connectorProvider;
    private readonly IEventChannel _eventChannel;
    private readonly ILogger<BackpackManager> _logger;

    private readonly ConcurrentDictionary<Guid, IBackpackConnector> _backpackConnectors = new();

    public BackpackManager(IBackpackConnectionFactory connectionFactory, IHardwareQueryHandler queryHandler, IBackpackConnectorProvider connectorProvider, IEventChannel eventChannel, ILogger<BackpackManager> logger)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _queryHandler = queryHandler ?? throw new ArgumentNullException(nameof(queryHandler));
        _connectorProvider = connectorProvider ?? throw new ArgumentNullException(nameof(connectorProvider));
        _eventChannel = eventChannel ?? throw new ArgumentNullException(nameof(eventChannel));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        IEnumerable<Query.Abstractions.Models.SerialELRSBackpackInterface> backpacks = await _queryHandler.GetAllSerialELRSBackpackInterfaces();

        foreach (Query.Abstractions.Models.SerialELRSBackpackInterface backpack in backpacks)
        {
            try
            {
                IBackpackConnection connection = _connectionFactory.Create(backpack.ComPort);
                BackpackConnector connector = new(backpack.Id, connection);

                _connectorProvider.SetBackpackConnector(backpack.Id, connector);
                _backpackConnectors[backpack.Id] = connector;

                await connector.Start();
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Failed to start connection for {Id}", backpack.Id);
            }
        }

        await _eventChannel.On<ELRSBackpackInterfaceConfigured>(async e =>
        {
            try
            {
                await HandleBackpackConfigured(e);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Failed to reconfigure connection for {Id}", e.Id);
            }
        }, stoppingToken);
    }

    private async Task HandleBackpackConfigured(ELRSBackpackInterfaceConfigured e)
    {
        if (_backpackConnectors.TryGetValue(e.Id, out IBackpackConnector? existingConnector))
        {
            await existingConnector.Stop();
            _backpackConnectors.TryRemove(e.Id, out _);
        }

        IBackpackConnection connection = _connectionFactory.Create(e.ComPort);
        BackpackConnector connector = new(e.Id, connection);

        _connectorProvider.SetBackpackConnector(e.Id, connector);
        _backpackConnectors[e.Id] = connector;

        await connector.Start();
    }
}
