using EventDbLite.Aggregates;

namespace NaeTime.Online.Web.Domain;

public class ClubSession : AggregateRoot<Guid>
{
    public Guid ClubId { get; private set; }
    public bool IsCancelled { get; private set; }
    public Guid? LinkId { get; private set; }
    public Guid? ClientSessionId { get; private set; }

    public ClubSession()
    {
    }

    public ClubSession(Guid id, Guid clubId, string name, DateTime startsUtc, string? location, string? description)
    {
        Raise(new ClubSessionScheduled(id, clubId, name, startsUtc, location, description));
    }

    public void ChangeDetails(string name, DateTime startsUtc, string? location, string? description)
        => Raise(new ClubSessionDetailsChanged(Id, name, startsUtc, location, description));

    public void Cancel()
    {
        if (!IsCancelled)
        {
            Raise(new ClubSessionCancelled(Id));
        }
    }

    /// <summary>
    /// Links a client session, returning the link to sync its timing to. Linking the session that's already linked keeps the link (so
    /// the device can carry on syncing); linking another starts a new one.
    /// </summary>
    public Guid Link(Guid clientSessionId, string clientSessionName, string? deviceName, string userId)
    {
        if (IsCancelled)
        {
            throw new InvalidOperationException("The session was cancelled.");
        }
        if (LinkId is Guid existing && ClientSessionId == clientSessionId)
        {
            return existing;
        }
        Guid linkId = Guid.NewGuid();
        Raise(new ClubSessionLinked(Id, linkId, clientSessionId, clientSessionName, deviceName, userId, DateTime.UtcNow));
        return linkId;
    }

    public void Unlink()
    {
        if (LinkId is Guid linkId)
        {
            Raise(new ClubSessionUnlinked(Id, linkId));
        }
    }

    private void When(ClubSessionScheduled scheduled)
    {
        Id = scheduled.SessionId;
        ClubId = scheduled.ClubId;
    }

    private void When(ClubSessionCancelled _) => IsCancelled = true;

    private void When(ClubSessionLinked linked)
    {
        LinkId = linked.LinkId;
        ClientSessionId = linked.ClientSessionId;
    }

    private void When(ClubSessionUnlinked _)
    {
        LinkId = null;
        ClientSessionId = null;
    }
}
