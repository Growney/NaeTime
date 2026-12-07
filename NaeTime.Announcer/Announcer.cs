using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Announcer.Abstractions;
using NaeTime.Announcer.Models;
using System.Threading.Channels;

namespace NaeTime.Announcer;
public class Announcer(ILogger<Announcer> logger, Channel<Announcement> announcementChannel, IAnnouncementFilter filter, ISpeechProvider speechProvider, AnnouncerQuietPeriod quietPeriod) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {

            try
            {
                Announcement nextAnnouncement = await announcementChannel.Reader.ReadAsync(stoppingToken);
                await quietPeriod.WaitAsync(stoppingToken);

                if (nextAnnouncement.ExpiresUtc < DateTime.UtcNow)
                {
                    continue;
                }
                if (!await filter.ShouldAnnounce(nextAnnouncement))
                {
                    continue;
                }

                string? message = nextAnnouncement.GetMessageWhenSpoken is null ? nextAnnouncement.Message : nextAnnouncement.GetMessageWhenSpoken();
                if (string.IsNullOrWhiteSpace(message))
                {
                    continue;
                }

                await speechProvider.SpeakAsync(message);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to speak announcement");
            }
        }
    }
}
