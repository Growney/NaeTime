using Microsoft.AspNetCore.SignalR.Client;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Services;

public class RssiService : IAsyncDisposable
{
    public event Action<RssiValue>? OnRssiReceived;

    public HubConnection Connection { get; }
    public RssiService(string baseAddress)
    {
        string url = $"{baseAddress}/rssiHub";
        Connection = new HubConnectionBuilder()
            .WithUrl(url)
            .WithAutomaticReconnect()
            .Build();

        Connection.On<RssiValue>("ReceiveRssi", (rssiValue) =>
        {
            OnRssiReceived?.Invoke(rssiValue);
        });
    }

    private Task? _startTask;
    private readonly object _startLock = new();

    public Task StartAsync()
    {
        lock (_startLock)
        {
            // Several tuners can be opened at once; share a single in-flight start instead of
            // calling StartAsync while the connection is already Connecting (which throws).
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
