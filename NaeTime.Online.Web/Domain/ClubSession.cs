using EventDbLite.Aggregates;

namespace NaeTime.Online.Web.Domain;

public class ClubSession : AggregateRoot<Guid>
{
    public const int MaxSignUps = 500;

    private readonly HashSet<Guid> _signedUp = [];

    public Guid ClubId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public bool IsCancelled { get; private set; }
    public Guid? LinkId { get; private set; }
    public Guid? ClientSessionId { get; private set; }
    /// <summary>The device timing the session; null when none is, or for links made before devices were identified.</summary>
    public Guid? DeviceId { get; private set; }
    public string? DeviceName { get; private set; }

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
    /// Starts timing the session on a device, returning the link to sync its timing to. Only one device times a session: starting it
    /// on another is refused until it's released. The device timing it starting it again with the same session keeps the link (so it
    /// can carry on syncing); with another of its sessions it starts a new one.
    /// </summary>
    /// <exception cref="SessionTimedElsewhereException">Another device is timing it.</exception>
    public Guid StartTiming(Guid clientSessionId, string clientSessionName, Guid deviceId, string? deviceName, Guid trackId, string? trackName, string userId)
    {
        if (IsCancelled)
        {
            throw new InvalidOperationException("The session was cancelled.");
        }
        if (LinkId is Guid existing)
        {
            // Links from before devices were identified can be taken over, as there's no telling which device made them.
            if (DeviceId is Guid timedBy && timedBy != deviceId)
            {
                throw new SessionTimedElsewhereException($"{Name} is already being timed{(DeviceName != null ? $" on {DeviceName}" : " on another device")}. Release it on NaeTime Online to time it here.");
            }
            if (ClientSessionId == clientSessionId && DeviceId == deviceId)
            {
                return existing;
            }
        }
        Guid linkId = Guid.NewGuid();
        Raise(new ClubSessionLinked(Id, linkId, clientSessionId, clientSessionName, deviceName, userId, DateTime.UtcNow, deviceId, trackId, trackName));
        return linkId;
    }

    /// <summary>Signs a pilot up to fly the session. Signing up again changes nothing.</summary>
    public void SignUp(Guid pilotId)
    {
        if (IsCancelled)
        {
            throw new InvalidOperationException("The session was cancelled.");
        }
        if (_signedUp.Count >= MaxSignUps)
        {
            throw new InvalidOperationException($"A session can have at most {MaxSignUps} pilots signed up.");
        }
        if (!_signedUp.Contains(pilotId))
        {
            Raise(new ClubSessionPilotSignedUp(Id, pilotId, DateTime.UtcNow));
        }
    }

    public void Withdraw(Guid pilotId)
    {
        if (_signedUp.Contains(pilotId))
        {
            Raise(new ClubSessionPilotWithdrew(Id, pilotId));
        }
    }

    /// <summary>Releases the session from the device timing it, so another can start it.</summary>
    public void Release()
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
        Name = scheduled.Name;
    }

    private void When(ClubSessionDetailsChanged changed) => Name = changed.Name;

    private void When(ClubSessionCancelled _) => IsCancelled = true;

    private void When(ClubSessionPilotSignedUp signedUp) => _signedUp.Add(signedUp.PilotId);

    private void When(ClubSessionPilotWithdrew withdrew) => _signedUp.Remove(withdrew.PilotId);

    private void When(ClubSessionLinked linked)
    {
        LinkId = linked.LinkId;
        ClientSessionId = linked.ClientSessionId;
        DeviceId = linked.DeviceId;
        DeviceName = linked.DeviceName;
    }

    private void When(ClubSessionUnlinked _)
    {
        LinkId = null;
        ClientSessionId = null;
        DeviceId = null;
        DeviceName = null;
    }
}

/// <summary>Another device is timing the session, so this one can't publish to it.</summary>
public class SessionTimedElsewhereException(string message) : InvalidOperationException(message);
