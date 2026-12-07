using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.Node.Esp32.Abstractions;
using NaeTime.Query.Abstractions;
using System.Collections.Concurrent;
using System.Net;

namespace NaeTime.Hardware.Node.Esp32;

internal class NodeManager : BackgroundService
{
    private readonly INodeConnectionFactory _connectionFactory;
    private readonly IHardwareQueryHandler _queryHandler;
    private readonly INodeConnectionProvider _connectionProvider;
    private readonly IEventChannel _eventChannel;
    private readonly ILogger<NodeManager> _logger;

    private readonly ConcurrentDictionary<Guid, INodeConnection> _nodeConnections = new();

    public NodeManager(INodeConnectionFactory connectionFactory, IHardwareQueryHandler queryHandler, INodeConnectionProvider connectionProvider, IEventChannel eventChannel, ILogger<NodeManager> logger)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _queryHandler = queryHandler ?? throw new ArgumentNullException(nameof(queryHandler));
        _connectionProvider = connectionProvider ?? throw new ArgumentNullException(nameof(connectionProvider));
        _eventChannel = eventChannel ?? throw new ArgumentNullException(nameof(eventChannel));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        IEnumerable<Query.Abstractions.Models.NaeTimeNode> devices = await _queryHandler.GetAllNaeTimeNodes();

        foreach (Query.Abstractions.Models.NaeTimeNode device in devices)
        {
            try
            {
                INodeConnection connection = device switch
                {
                    Query.Abstractions.Models.NetworkNaeTimeNode ethernetDevice => _connectionFactory.CreateTcpConnection(device.Id, ethernetDevice.Host, ethernetDevice.Port),
                    _ => throw new NotSupportedException($"NaeTime node device type {device.GetType().FullName} is not supported.")
                };

                _connectionProvider.SetNodeConnection(device.Id, connection);
                _nodeConnections[device.Id] = connection;

                await connection.Start();
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Failed to start connection for {Id}", device.Id);
            }
        }

        await _eventChannel.On<NaeTimeNodeInterfaceConfigured>(async e =>
        {
            try
            {
                await HandleNodeConfigured(e);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Failed to reconfigure connection for {Id}", e.Id);
            }
        }, stoppingToken);
    }

    private async Task HandleNodeConfigured(NaeTimeNodeInterfaceConfigured e)
    {
        // Host is an IP address or a domain name; it is resolved each time the connection is made
        if (string.IsNullOrWhiteSpace(e.Host))
        {
            return;
        }

        if (_nodeConnections.TryGetValue(e.Id, out INodeConnection? existingConnection))
        {
            await existingConnection.Stop();
            _nodeConnections.TryRemove(e.Id, out _);
        }

        INodeConnection connection = _connectionFactory.CreateTcpConnection(e.Id, e.Host, e.Port);

        _connectionProvider.SetNodeConnection(e.Id, connection);
        _nodeConnections[e.Id] = connection;

        await connection.Start();
    }
}
