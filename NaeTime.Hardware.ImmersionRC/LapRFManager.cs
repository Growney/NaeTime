using Microsoft.Extensions.Hosting;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.ImmersionRC.Abstractions;
using NaeTime.Query.Abstractions;
using System.Collections.Concurrent;
using System.Net;

namespace NaeTime.Hardware.ImmersionRC;

internal class LapRFManager : BackgroundService
{
    private readonly ILapRFConnectionFactory _connectionFactory;
    private readonly IHardwareQueryHandler _queryHandler;
    private readonly ILapRFConnectionProvider _connectionProvider;
    private readonly IEventChannel _eventChannel;

    private readonly ConcurrentDictionary<Guid, ILapRFConnection> _lapRFConnections = new();

    public LapRFManager(ILapRFConnectionFactory connectionFactory, IHardwareQueryHandler queryHandler, ILapRFConnectionProvider connectionProvider, IEventChannel eventChannel)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _queryHandler = queryHandler ?? throw new ArgumentNullException(nameof(queryHandler));
        _connectionProvider = connectionProvider ?? throw new ArgumentNullException(nameof(connectionProvider));
        _eventChannel = eventChannel ?? throw new ArgumentNullException(nameof(eventChannel));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        IEnumerable<Query.Abstractions.Models.ImmersionRCLapRF> devices = await _queryHandler.GetAllImmersionRCLapRFs();

        foreach (Query.Abstractions.Models.ImmersionRCLapRF device in devices)
        {
            ILapRFConnection connection = device switch
            {
                Query.Abstractions.Models.Ethernet8ChannelImmersionRCLapRF ethernetDevice => _connectionFactory.CreateEthernetConnection(device.Id, IPAddress.Parse(ethernetDevice.IPAddress), ethernetDevice.Port),
                _ => throw new NotSupportedException($"LapRF device type {device.GetType().FullName} is not supported.")
            };

            _connectionProvider.SetLapRFConnection(device.Id, connection);
            _lapRFConnections[device.Id] = connection;

            await connection.Start();
        }

        await _eventChannel.On<ImmersionRCLapRFInterfaceConfigured>(HandleLapRFConfigured, stoppingToken);
    }

    private async Task HandleLapRFConfigured(ImmersionRCLapRFInterfaceConfigured e)
    {
        if (!IPAddress.TryParse(e.IPAddress, out IPAddress? address))
        {
            return;
        }

        if (_lapRFConnections.TryGetValue(e.Id, out ILapRFConnection? existingConnection))
        {
            await existingConnection.Stop();
            _lapRFConnections.TryRemove(e.Id, out _);
        }

        ILapRFConnection connection = _connectionFactory.CreateEthernetConnection(e.Id, address, e.Port);

        _connectionProvider.SetLapRFConnection(e.Id, connection);
        _lapRFConnections[e.Id] = connection;

        await connection.Start();
    }
}
