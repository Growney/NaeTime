using NaeTime.Announcer.Abstractions;
using NaeTime.Announcer.Models;
using System;
using System.Collections.Generic;
using System.Text;

namespace NaeTime.Announcer;

public class AllowAllAnnouncementFilter : IAnnouncementFilter
{
    public Task<bool> ShouldAnnounce(Announcement announcement) => Task.FromResult(true);
}
