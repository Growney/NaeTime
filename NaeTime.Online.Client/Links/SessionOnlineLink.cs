using EventDbLite.Aggregates;
using NaeTime.Events.Domain;

namespace NaeTime.Online.Client.Links;

/// <summary>Whether a session on this device is linked to a club session in NaeTime Online. Keyed by the session's id.</summary>
public class SessionOnlineLink : AggregateRoot<Guid>
{
    public bool IsLinked { get; private set; }
    public Guid? LinkId { get; private set; }

    public void Link(Guid sessionId, Guid onlineSessionId, Guid linkId, string onlineSessionName, string clubName, string serverUrl, string resultsUrl)
    {
        if (IsLinked && LinkId == linkId)
        {
            return;
        }
        Raise(new OnlineSessionLinked(sessionId, onlineSessionId, linkId, onlineSessionName, clubName, serverUrl, resultsUrl, DateTime.UtcNow));
    }

    public void Unlink()
    {
        if (IsLinked)
        {
            Raise(new OnlineSessionUnlinked(Id));
        }
    }

    private void When(OnlineSessionLinked linked)
    {
        Id = linked.SessionId;
        IsLinked = true;
        LinkId = linked.LinkId;
    }

    private void When(OnlineSessionUnlinked _)
    {
        IsLinked = false;
        LinkId = null;
    }
}
