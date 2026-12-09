using Microsoft.AspNetCore.SignalR.Client;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Services;

public class RssiService : IAsyncDisposable
{
    public event Action<RssiValue>? OnRssiReceived;
    /// <summary>What a timer's pass detection sees on a lane, about 10 times a second (NaeTime nodes only).</summary>
    public event Action<LaneDetectionStatus>? OnLaneDetectionReceived;
    /// <summary>A peak a timer found on a lane, counted as a pass or rejected (NaeTime nodes only).</summary>
    public event Action<LanePeakDetected>? OnLanePeakReceived;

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
        Connection.On<LaneDetectionStatus>("ReceiveLaneDetection", status => OnLaneDetectionReceived?.Invoke(status));
        Connection.On<LanePeakDetected>("ReceiveLanePeak", peak => OnLanePeakReceived?.Invoke(peak));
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
