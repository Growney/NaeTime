using Microsoft.AspNetCore.SignalR.Client;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Services;

/// <summary>
/// The live RSSI readings, pass detection levels and peaks from the timers. Components <see cref="Listen"/> for what they show; the
/// server is asked for just what they want between them, and sends it in batches a few times a second. The connection is only open
/// while something is listening (and for a little while after, so moving between pages doesn't reconnect).
/// </summary>
public sealed class RssiService : IAsyncDisposable
{
    private static readonly TimeSpan _idleTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan _retryInterval = TimeSpan.FromSeconds(2);

    private readonly HubConnection _connection;
    private readonly object _lock = new();
    private readonly List<RssiListener> _listeners = new();
    // Only one start, stop or subscribe at a time
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    // What the server was last asked for; null when it hasn't been on this connection (it forgets on reconnecting)
    private RssiSubscription? _sent;
    private DateTime _idleSinceUtc;
    private bool _retrying;
    private bool _disposed;

    public RssiService(string baseAddress)
    {
        _connection = new HubConnectionBuilder()
            .WithUrl($"{baseAddress}/rssiHub")
            .WithAutomaticReconnect()
            .Build();

        _connection.On<RssiBatch>("ReceiveRssiBatch", OnBatch);
        // Not awaited here: subscribing waits for the server's answer, which arrives on the connection these are raised on
        _connection.Reconnected += connectionId =>
        {
            _sent = null;
            _ = SyncAsync();
            return Task.CompletedTask;
        };
        // Also raised when it gave up reconnecting
        _connection.Closed += exception =>
        {
            _sent = null;
            RetryLater();
            return Task.CompletedTask;
        };
    }

    /// <summary>Starts listening: <paramref name="onBatch"/> is called with each batch until the listener is disposed.</summary>
    /// <param name="onBatch">
    /// Called on the connection's thread with all of each batch, which includes what other listeners want, so check what's in it.
    /// Keep it quick, and hand anything slow (such as drawing) on.
    /// </param>
    public RssiListener Listen(RssiSubscription wants, Action<RssiBatch> onBatch)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RssiListener listener = new(this, wants, onBatch);
        lock (_lock)
        {
            _listeners.Add(listener);
        }
        listener.Ready = SyncAsync();
        return listener;
    }

    internal Task Change(RssiListener listener, RssiSubscription wants)
    {
        lock (_lock)
        {
            listener.Wants = wants;
        }
        return SyncAsync();
    }

    internal void Remove(RssiListener listener)
    {
        bool idle;
        lock (_lock)
        {
            if (!_listeners.Remove(listener))
            {
                return;
            }
            idle = _listeners.Count == 0;
            if (idle)
            {
                _idleSinceUtc = DateTime.UtcNow;
            }
        }
        // The server is told straight away; the connection is closed if nothing has listened again by the timeout
        _ = SyncAsync();
        if (idle)
        {
            _ = StopWhenIdleAsync();
        }
    }

    private void OnBatch(RssiBatch batch)
    {
        RssiListener[] listeners;
        lock (_lock)
        {
            listeners = _listeners.ToArray();
        }
        foreach (RssiListener listener in listeners)
        {
            try
            {
                listener.Receive(batch);
            }
            catch
            {
                // One listener failing doesn't stop the others getting it
            }
        }
    }

    /// <summary>Opens or closes the connection, and asks the server for what the listeners want, as needed.</summary>
    private async Task SyncAsync()
    {
        await _syncLock.WaitAsync();
        try
        {
            if (_disposed)
            {
                return;
            }

            bool listening;
            RssiSubscription wants = RssiSubscription.None;
            DateTime idleSinceUtc;
            lock (_lock)
            {
                listening = _listeners.Count > 0;
                foreach (RssiListener listener in _listeners)
                {
                    wants = wants.Union(listener.Wants);
                }
                idleSinceUtc = _idleSinceUtc;
            }

            if (!listening)
            {
                if (_connection.State == HubConnectionState.Disconnected)
                {
                    return;
                }
                if (DateTime.UtcNow - idleSinceUtc >= _idleTimeout)
                {
                    await _connection.StopAsync();
                    _sent = null;
                    return;
                }
                // Until then, the server is asked for nothing
            }

            if (_connection.State == HubConnectionState.Disconnected)
            {
                _sent = null;
                await _connection.StartAsync();
            }
            // Reconnecting, it subscribes again once reconnected
            if (_connection.State == HubConnectionState.Connected && !wants.Equals(_sent))
            {
                await _connection.InvokeAsync("Subscribe", wants);
                _sent = wants;
            }
        }
        catch (Exception)
        {
            // Couldn't connect, or the connection was lost part way (or it's being disposed, when it isn't tried again)
            _sent = null;
            RetryLater();
        }
        finally
        {
            _syncLock.Release();
        }
    }

    private async Task StopWhenIdleAsync()
    {
        await Task.Delay(_idleTimeout + TimeSpan.FromMilliseconds(100));
        await SyncAsync();
    }

    private void RetryLater()
    {
        lock (_lock)
        {
            if (_retrying || _disposed || _listeners.Count == 0)
            {
                return;
            }
            _retrying = true;
        }
        _ = RetryAsync();
    }

    private async Task RetryAsync()
    {
        await Task.Delay(_retryInterval);
        lock (_lock)
        {
            _retrying = false;
        }
        await SyncAsync();
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        await _connection.DisposeAsync();
    }
}

/// <summary>Something listening to <see cref="RssiService"/>. Disposing it stops it being called.</summary>
public sealed class RssiListener : IDisposable
{
    private readonly RssiService _service;
    private readonly Action<RssiBatch> _onBatch;
    private volatile bool _disposed;

    internal RssiListener(RssiService service, RssiSubscription wants, Action<RssiBatch> onBatch)
    {
        _service = service;
        Wants = wants;
        _onBatch = onBatch;
    }

    public RssiSubscription Wants { get; internal set; }

    /// <summary>
    /// Completes once the server has been asked for what this wants, so it's sent from then on; or asking failed, in which case it's
    /// asked again shortly.
    /// </summary>
    public Task Ready { get; internal set; } = Task.CompletedTask;

    /// <summary>Changes what this listens for, such as when the lane shown changes.</summary>
    public Task Change(RssiSubscription wants)
    {
        if (_disposed || wants.Equals(Wants))
        {
            return Task.CompletedTask;
        }
        return Ready = _service.Change(this, wants);
    }

    internal void Receive(RssiBatch batch)
    {
        if (!_disposed)
        {
            _onBatch(batch);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _service.Remove(this);
    }
}
