using NaeTime.Announcer.Models;
using System;
using System.Collections.Generic;
using System.Text;

namespace NaeTime.Announcer.Abstractions;

public interface IAnnouncementFilter
{
    Task<bool> ShouldAnnounce(Announcement announcement);
}
