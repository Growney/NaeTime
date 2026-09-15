using NaeTime.Announcer.Models;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Channels;

namespace NaeTime.Announcer;

public static class ChannelAnnouncementExtensions
{
    public static ValueTask WriteAsync(this Channel<Announcement> channel, string announcement, Guid sessionId, Guid pilotId, Guid trackId, bool isLive)
    {
        Dictionary<string, object> data = new()
        {
            {DataKeys.PilotId, pilotId },
            {DataKeys.SessionId, sessionId },
            {DataKeys.TrackId, trackId },
            {DataKeys.IsLive, isLive }
        };

        return channel.Writer.WriteAsync(new Announcement(announcement, data));
    }
}
