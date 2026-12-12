using Microsoft.AspNetCore.SignalR;
using NaeTime.Client.BlazorWebApp.Services;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Hubs;

/// <summary>
/// Live RSSI. Each connection says what it wants with <see cref="Subscribe"/> and is sent just that, in batches, as
/// <c>ReceiveRssiBatch</c> (see <see cref="RssiDistributionService"/>). Nothing is sent until it has subscribed.
/// </summary>
public class RssiHub : Hub
{
    private readonly RssiDistributionService _distribution;

    public RssiHub(RssiDistributionService distribution)
    {
        _distribution = distribution;
    }

    /// <summary>Replaces what this connection is sent.</summary>
    public void Subscribe(RssiSubscription subscription) => _distribution.Subscribe(Context.ConnectionId, subscription);

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _distribution.Unsubscribe(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}
