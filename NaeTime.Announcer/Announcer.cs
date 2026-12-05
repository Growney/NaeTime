using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Announcer.Abstractions;
using NaeTime.Announcer.Models;
using System.Threading.Channels;

namespace NaeTime.Announcer;
public class Announcer(ILogger<Announcer> logger, Channel<Announcement> announcementChannel, IAnnouncementFilter filter,  ISpeechProvider speechProvider) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {

            try
            {
                Announcement nextAnnouncement = await announcementChannel.Reader.ReadAsync(stoppingToken);
                if (!await filter.ShouldAnnounce(nextAnnouncement))
                {
                    continue;
                }

                await speechProvider.SpeakAsync(nextAnnouncement.Message);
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
