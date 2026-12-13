using EventDbLite.Aggregates;
using NaeTime.Events.Domain;

namespace NaeTime.Online.Client.Links;

/// <summary>Whether a session on this device is timing a club session in NaeTime Online. Keyed by the session's id.</summary>
public class SessionOnlineLink : AggregateRoot<Guid>
{
    public bool IsLinked { get; private set; }
    public Guid? LinkId { get; private set; }

    public void Link(Guid sessionId, Guid onlineSessionId, Guid linkId, string onlineSessionName, Guid clubId, string clubName, string serverUrl, string resultsUrl)
    {
        if (IsLinked && LinkId == linkId)
        {
            return;
        }
        Raise(new OnlineSessionLinked(sessionId, onlineSessionId, linkId, onlineSessionName, clubName, serverUrl, resultsUrl, DateTime.UtcNow, clubId));
    }

    public void Unlink()
    {
        if (IsLinked)
        {
            Raise(new OnlineSessionUnlinked(Id));
        }
    }

    /// <summary>Records that signed up pilots were brought into the session, so they aren't again.</summary>
    public void RecordPilotsImported(IEnumerable<Guid> onlinePilotIds)
    {
        List<Guid> imported = onlinePilotIds.Where(x => !_importedPilots.Contains(x)).Distinct().ToList();
        if (imported.Count > 0)
        {
            Raise(new OnlineSessionPilotsImported(Id, imported));
        }
    }

    private readonly HashSet<Guid> _importedPilots = [];

    private void When(OnlineSessionPilotsImported imported) => _importedPilots.UnionWith(imported.OnlinePilotIds);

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
