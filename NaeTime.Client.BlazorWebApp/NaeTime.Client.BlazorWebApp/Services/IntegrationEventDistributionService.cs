using Microsoft.AspNetCore.SignalR;
using NaeTime.Client.BlazorWebApp.Hubs;
using NaeTime.Events.Integration.Channel;

namespace NaeTime.Client.BlazorWebApp.Services;

public class IntegrationEventDistributionService : BackgroundService
{
    private readonly EventChannel _eventChannel;
    private readonly IHubContext<IntegrationEventHub> _hubContext;
    private readonly ILogger<IntegrationEventDistributionService> _logger;

    public IntegrationEventDistributionService(EventChannel eventChannel, IHubContext<IntegrationEventHub> hubContext, ILogger<IntegrationEventDistributionService> logger)
    {
        _eventChannel = eventChannel;
        _hubContext = hubContext;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (EventEnvelope envelope in _eventChannel.SubscribeEnvelopesAsync(stoppingToken))
        {
            try
            {
                await _hubContext.Clients.All.SendAsync("ReceiveIntegrationEvent", envelope.EventType.AssemblyQualifiedName, envelope.Event, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Failed to distribute integration event {EventType}", envelope.EventType.Name);
            }
        }
    }
}
