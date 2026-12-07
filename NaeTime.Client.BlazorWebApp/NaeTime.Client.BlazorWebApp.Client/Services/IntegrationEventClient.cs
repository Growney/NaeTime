using Microsoft.AspNetCore.SignalR.Client;
using NaeTime.Events.Integration.Channel;
using System.Text.Json;

namespace NaeTime.Client.BlazorWebApp.Client.Services;

public class IntegrationEventClient : IAsyncDisposable
{
    // SignalR's JSON hub protocol camel-cases payloads, so events must be read back with matching
    // (case-insensitive, camelCase) options or every property silently deserializes to its default.
    private static readonly JsonSerializerOptions PayloadSerializerOptions = new(JsonSerializerDefaults.Web);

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

            object? @event = json.Deserialize(eventType, PayloadSerializerOptions);
            if (@event is not null)
            {
                eventChannel.TryPublish(eventType, @event);
            }
        });
    }

    private readonly object _startLock = new();
    private Task? _startTask;

    /// <summary>
    /// Connects to the server's events. Safe to call (and await) from more than one place: callers share the one connection
    /// attempt, and a failed attempt is retried by the next caller.
    /// </summary>
    public Task StartAsync()
    {
        lock (_startLock)
        {
            if (_startTask == null || (_startTask.IsCompleted && Connection.State == HubConnectionState.Disconnected))
            {
                _startTask = Connection.StartAsync();
            }
            return _startTask;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Connection.StopAsync();
        await Connection.DisposeAsync();
    }
}
