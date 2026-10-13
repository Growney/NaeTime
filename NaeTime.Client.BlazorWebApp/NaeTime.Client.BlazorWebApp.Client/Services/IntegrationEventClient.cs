using Microsoft.AspNetCore.SignalR.Client;
using NaeTime.Events.Integration.Channel;
using System.Text.Json;

namespace NaeTime.Client.BlazorWebApp.Client.Services;

public class IntegrationEventClient : IAsyncDisposable
{
    public HubConnection Connection { get; }

    public IntegrationEventClient(string baseAddress, EventChannel eventChannel)
    {
        string url = $"{baseAddress}/integrationEventHub";
        Connection = new HubConnectionBuilder()
            .WithUrl(url)
            .WithAutomaticReconnect()
            .Build();

        Connection.On<string, object>("ReceiveIntegrationEvent", (eventTypeName, payload) =>
        {
            Type? eventType = Type.GetType(eventTypeName);
            if (eventType is null || payload is not JsonElement json)
            {
                return;
            }

            object? @event = json.Deserialize(eventType);
            if (@event is not null)
            {
                eventChannel.TryPublish(eventType, @event);
            }
        });
    }

    public Task StartAsync()
    {
        if (Connection.State == HubConnectionState.Connected)
        {
            return Task.CompletedTask;
        }

        return Connection.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await Connection.StopAsync();
        await Connection.DisposeAsync();
    }
}
