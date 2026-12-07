using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Announcer.Models;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;
using System.Threading.Channels;

namespace NaeTime.Announcer;

/// <summary>
/// Announces when a timer connects or disconnects.
/// A disconnection is only announced for timers that have been announced as connected since start up,
/// so the initial "mark as disconnected" resets on application start don't produce announcements.
/// </summary>
public class TimerConnectionStatusAnnouncer(ILogger<TimerConnectionStatusAnnouncer> logger, IEventChannel eventChannel, Channel<Announcement> announcerChannel, IHardwareQueryHandler hardwareQueryHandler) : BackgroundService
{
    private readonly HashSet<Guid> _connectedTimers = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (TimerConnectionStatusChanged statusChanged in eventChannel.SubscribeAsync<TimerConnectionStatusChanged>(stoppingToken))
        {
            try
            {
                if (statusChanged.IsConnected)
                {
                    _connectedTimers.Add(statusChanged.TimerId);
                }
                else if (!_connectedTimers.Remove(statusChanged.TimerId))
                {
                    // Timer was never connected (or already reported disconnected) - nothing to announce
                    continue;
                }

                TimerDetails details = await hardwareQueryHandler.GetDetails(statusChanged.TimerId);
                string status = statusChanged.IsConnected ? "connected" : "disconnected";

                Dictionary<string, object> data = new()
                {
                    { DataKeys.TimerId, statusChanged.TimerId },
                    { DataKeys.IsConnected, statusChanged.IsConnected }
                };

                await announcerChannel.Writer.WriteAsync(new Announcement($"{details.Name} {status}", data), stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Failed to announce {StatusChanged}", statusChanged);
            }
        }
    }
}
