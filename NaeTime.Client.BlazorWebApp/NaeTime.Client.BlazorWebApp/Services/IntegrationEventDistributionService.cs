using Microsoft.AspNetCore.SignalR;
using NaeTime.Client.BlazorWebApp.Hubs;
using NaeTime.Events.Integration.Channel;
using System.Threading.Channels;

namespace NaeTime.Client.BlazorWebApp.Services;

public class IntegrationEventDistributionService : BackgroundService
{
    private readonly ChannelReader<EventEnvelope> _reader;
    private readonly IHubContext<IntegrationEventHub> _hubContext;

    public IntegrationEventDistributionService(ChannelReader<EventEnvelope> reader, IHubContext<IntegrationEventHub> hubContext)
    {
        _reader = reader;
        _hubContext = hubContext;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (EventEnvelope envelope in _reader.ReadAllAsync(stoppingToken))
        {
            await _hubContext.Clients.All.SendAsync("ReceiveIntegrationEvent", envelope.EventType.AssemblyQualifiedName, envelope.Event, stoppingToken);
        }
    }
}
