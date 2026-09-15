using Microsoft.Extensions.Hosting;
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

    private readonly ConcurrentDictionary<Guid, INodeConnection> _nodeConnections = new();

    public NodeManager(INodeConnectionFactory connectionFactory, IHardwareQueryHandler queryHandler, INodeConnectionProvider connectionProvider, IEventChannel eventChannel)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _queryHandler = queryHandler ?? throw new ArgumentNullException(nameof(queryHandler));
        _connectionProvider = connectionProvider ?? throw new ArgumentNullException(nameof(connectionProvider));
        _eventChannel = eventChannel ?? throw new ArgumentNullException(nameof(eventChannel));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        IEnumerable<Query.Abstractions.Models.NaeTimeNode> devices = await _queryHandler.GetAllNaeTimeNodes();

        foreach (Query.Abstractions.Models.NaeTimeNode device in devices)
        {
            INodeConnection connection = device switch
            {
                Query.Abstractions.Models.NetworkNaeTimeNode ethernetDevice => _connectionFactory.CreateTcpConnection(device.Id, IPAddress.Parse(ethernetDevice.IPAddress), ethernetDevice.Port),
                _ => throw new NotSupportedException($"NaeTime node device type {device.GetType().FullName} is not supported.")
            };

            _connectionProvider.SetNodeConnection(device.Id, connection);
            _nodeConnections[device.Id] = connection;

            await connection.Start();
        }

        await _eventChannel.On<NaeTimeNodeInterfaceConfigured>(HandleNodeConfigured, stoppingToken);
    }

    private async Task HandleNodeConfigured(NaeTimeNodeInterfaceConfigured e)
    {
        if (!IPAddress.TryParse(e.IPAddress, out IPAddress? address))
        {
            return;
        }

        if (_nodeConnections.TryGetValue(e.Id, out INodeConnection? existingConnection))
        {
            await existingConnection.Stop();
            _nodeConnections.TryRemove(e.Id, out _);
        }

        INodeConnection connection = _connectionFactory.CreateTcpConnection(e.Id, address, e.Port);

        _connectionProvider.SetNodeConnection(e.Id, connection);
        _nodeConnections[e.Id] = connection;

        await connection.Start();
    }
}
