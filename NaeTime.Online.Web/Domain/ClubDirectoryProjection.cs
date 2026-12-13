using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace NaeTime.Online.Web.Domain;

public record ClubView(Guid Id, string Name, string Slug, string? Description, string TimeZoneId, DateTime CreatedUtc, IReadOnlyDictionary<string, string> Organisers)
{
    public bool IsOrganiser(string? userId) => userId != null && Organisers.ContainsKey(userId);
}

/// <summary>The device timing a club session, whose timing is synced against the link.</summary>
/// <param name="LastSyncUtc">When the device last synced timing (to within <see cref="LinkedSession.SyncMarkerInterval"/>); null until it has.</param>
/// <param name="DeviceId">The device; null for links made before devices were identified.</param>
public record SessionLinkView(Guid LinkId, Guid ClientSessionId, string ClientSessionName, string? DeviceName, DateTime LinkedUtc, DateTime? LastSyncUtc, Guid? DeviceId)
{
    /// <summary>The device synced recently, so the session is probably being flown right now.</summary>
    public bool IsLive(DateTime utcNow) => LastSyncUtc.HasValue && utcNow - LastSyncUtc.Value < TimeSpan.FromMinutes(5);
}

/// <param name="TrackId">The NaeTime client track the session is flown on, once a device has started it.</param>
/// <param name="SignedUpPilots">The pilots signed up to fly it, in the order they signed up.</param>
public record ClubSessionView(Guid Id, Guid ClubId, string Name, DateTime StartsUtc, string? Location, string? Description, bool IsCancelled, SessionLinkView? Link, Guid? TrackId,
    IReadOnlyList<Guid> SignedUpPilots)
{
    public bool IsSignedUp(Guid? pilotId) => pilotId is Guid id && SignedUpPilots.Contains(id);
}

/// <summary>
/// A track a club's sessions are flown on: one of a NaeTime client's tracks, named as the client names it. Its results span every
/// session flown on it.
/// </summary>
/// <param name="Id">Identifies the track in the club, for its pages: the same client track in another club is another track.</param>
/// <param name="TrackId">The client's id for the track.</param>
public record ClubTrackView(Guid Id, Guid ClubId, Guid TrackId, string Name)
{
    public const string UnnamedTrack = "Unnamed track";

    public static Guid GetId(Guid clubId, Guid trackId)
    {
        Span<byte> key = stackalloc byte[32];
        clubId.TryWriteBytes(key);
        trackId.TryWriteBytes(key[16..]);
        return new Guid(SHA256.HashData(key).AsSpan(0, 16));
    }
}

/// <summary>Every club, club session and club track, for the site's pages. Kept up to date from the event store.</summary>
public class ClubDirectoryProjection
{
    private readonly ConcurrentDictionary<Guid, ClubView> _clubs = new();
    private readonly ConcurrentDictionary<Guid, ClubSessionView> _sessions = new();
    // linkId -> sessionId, including old links so their late uploads can be ignored
    private readonly ConcurrentDictionary<Guid, Guid> _links = new();
    // The latest name a device gave each club track.
    private readonly ConcurrentDictionary<(Guid ClubId, Guid TrackId), string> _trackNames = new();
    // ClubTrackView.Id -> the club and client track.
    private readonly ConcurrentDictionary<Guid, (Guid ClubId, Guid TrackId)> _tracks = new();

    public IReadOnlyList<ClubView> GetClubs() => _clubs.Values.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
    public ClubView? GetClub(Guid id) => _clubs.TryGetValue(id, out ClubView? club) ? club : null;
    public ClubView? GetClubBySlug(string slug) => _clubs.Values.FirstOrDefault(x => string.Equals(x.Slug, slug, StringComparison.OrdinalIgnoreCase));
    public IReadOnlyList<ClubView> GetClubsOrganisedBy(string userId) => GetClubs().Where(x => x.IsOrganiser(userId)).ToList();

    public ClubSessionView? GetSession(Guid id) => _sessions.TryGetValue(id, out ClubSessionView? session) ? session : null;
    public IReadOnlyList<ClubSessionView> GetSessions(Guid clubId) => _sessions.Values.Where(x => x.ClubId == clubId).OrderByDescending(x => x.StartsUtc).ToList();
    public IReadOnlyList<ClubSessionView> GetSessions() => _sessions.Values.OrderByDescending(x => x.StartsUtc).ToList();

    /// <summary>The session the link belongs to, while it's still the session's current link.</summary>
    public ClubSessionView? GetSessionByLink(Guid linkId)
        => _links.TryGetValue(linkId, out Guid sessionId) && GetSession(sessionId) is { Link.LinkId: Guid current } session && current == linkId ? session : null;

    /// <summary>The tracks the club's sessions have been flown on, by name.</summary>
    public IReadOnlyList<ClubTrackView> GetTracks(Guid clubId)
        => _sessions.Values.Where(x => x.ClubId == clubId && !x.IsCancelled && x.TrackId != null)
            .Select(x => x.TrackId!.Value).Distinct()
            .Select(x => GetTrack(clubId, x))
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public ClubTrackView? GetTrack(Guid id) => _tracks.TryGetValue(id, out (Guid ClubId, Guid TrackId) track) ? GetTrack(track.ClubId, track.TrackId) : null;

    /// <summary>The session's track, once a device has started it.</summary>
    public ClubTrackView? GetTrack(ClubSessionView session) => session.TrackId is Guid trackId ? GetTrack(session.ClubId, trackId) : null;

    private ClubTrackView GetTrack(Guid clubId, Guid trackId)
        => new(ClubTrackView.GetId(clubId, trackId), clubId, trackId, _trackNames.TryGetValue((clubId, trackId), out string? name) ? name : ClubTrackView.UnnamedTrack);

    /// <summary>The club's sessions flown on the track, soonest first.</summary>
    public IReadOnlyList<ClubSessionView> GetSessionsOnTrack(ClubTrackView track)
        => _sessions.Values.Where(x => x.ClubId == track.ClubId && x.TrackId == track.TrackId && !x.IsCancelled).OrderBy(x => x.StartsUtc).ToList();

    /// <summary>Waits briefly for a change that was just saved to reach the projection, so the page shown next includes it.</summary>
    public async Task WaitFor(Func<ClubDirectoryProjection, bool> condition)
    {
        DateTime giveUp = DateTime.UtcNow.AddSeconds(3);
        while (!condition(this) && DateTime.UtcNow < giveUp)
        {
            await Task.Delay(20).ConfigureAwait(false);
        }
    }

    private void When(ClubCreated created)
        => _clubs[created.ClubId] = new ClubView(created.ClubId, created.Name, created.Slug, created.Description, created.TimeZoneId, created.CreatedUtc, new Dictionary<string, string>());

    private void When(ClubDetailsChanged changed)
        => Update(_clubs, changed.ClubId, club => club with { Name = changed.Name, Description = changed.Description, TimeZoneId = changed.TimeZoneId });

    private void When(ClubOrganiserAdded added)
        => Update(_clubs, added.ClubId, club => club with { Organisers = new Dictionary<string, string>(club.Organisers) { [added.UserId] = added.UserName } });

    private void When(ClubOrganiserRemoved removed)
        => Update(_clubs, removed.ClubId, club =>
        {
            Dictionary<string, string> organisers = new(club.Organisers);
            organisers.Remove(removed.UserId);
            return club with { Organisers = organisers };
        });

    private void When(ClubSessionScheduled scheduled)
        => _sessions[scheduled.SessionId] = new ClubSessionView(scheduled.SessionId, scheduled.ClubId, scheduled.Name, scheduled.StartsUtc, scheduled.Location, scheduled.Description, false, null, null, []);

    private void When(ClubSessionPilotSignedUp signedUp)
        => Update(_sessions, signedUp.SessionId, session => session.SignedUpPilots.Contains(signedUp.PilotId)
            ? session
            : session with { SignedUpPilots = [.. session.SignedUpPilots, signedUp.PilotId] });

    private void When(ClubSessionPilotWithdrew withdrew)
        => Update(_sessions, withdrew.SessionId, session => session with { SignedUpPilots = session.SignedUpPilots.Where(x => x != withdrew.PilotId).ToList() });

    /// <summary>The sessions the pilot is signed up for, soonest first.</summary>
    public IReadOnlyList<ClubSessionView> GetSessionsSignedUpFor(Guid pilotId)
        => _sessions.Values.Where(x => x.SignedUpPilots.Contains(pilotId)).OrderBy(x => x.StartsUtc).ToList();

    private void When(ClubSessionDetailsChanged changed)
        => Update(_sessions, changed.SessionId, session => session with { Name = changed.Name, StartsUtc = changed.StartsUtc, Location = changed.Location, Description = changed.Description });

    private void When(ClubSessionCancelled cancelled) => Update(_sessions, cancelled.SessionId, session => session with { IsCancelled = true });

    private void When(ClubSessionLinked linked)
    {
        _links[linked.LinkId] = linked.SessionId;
        Update(_sessions, linked.SessionId, session => session with
        {
            Link = new SessionLinkView(linked.LinkId, linked.ClientSessionId, linked.ClientSessionName, linked.DeviceName, linked.LinkedUtc, null, linked.DeviceId),
        });
        if (linked.TrackId is Guid trackId)
        {
            SetTrack(linked.SessionId, trackId, linked.TrackName);
        }
    }

    private void When(ClubSessionUnlinked unlinked) => Update(_sessions, unlinked.SessionId, session => session.Link?.LinkId == unlinked.LinkId ? session with { Link = null } : session);

    private void When(LinkedSessionSynced synced)
    {
        if (!_links.TryGetValue(synced.LinkId, out Guid sessionId))
        {
            return;
        }
        Update(_sessions, sessionId, session => session.Link?.LinkId == synced.LinkId
            ? session with { Link = session.Link with { LastSyncUtc = synced.SyncedUtc } }
            : session);
    }

    // The device's session moved to another track, or this is the first the site has heard of its track.
    private void When(LinkedSessionDetailsChanged changed)
    {
        if (GetSessionByLink(changed.LinkId) is ClubSessionView session)
        {
            SetTrack(session.Id, changed.TrackId, null);
        }
    }

    private void When(LinkedTrackDetailsChanged changed)
    {
        if (_links.TryGetValue(changed.LinkId, out Guid sessionId) && GetSession(sessionId) is ClubSessionView session && changed.Name != null)
        {
            _trackNames[(session.ClubId, changed.TrackId)] = changed.Name;
        }
    }

    private void SetTrack(Guid sessionId, Guid trackId, string? trackName)
    {
        if (GetSession(sessionId) is not ClubSessionView session)
        {
            return;
        }
        _tracks[ClubTrackView.GetId(session.ClubId, trackId)] = (session.ClubId, trackId);
        if (!string.IsNullOrWhiteSpace(trackName))
        {
            _trackNames[(session.ClubId, trackId)] = trackName.Trim();
        }
        if (session.TrackId != trackId)
        {
            Update(_sessions, sessionId, x => x with { TrackId = trackId });
        }
    }

    private static void Update<T>(ConcurrentDictionary<Guid, T> items, Guid id, Func<T, T> update)
    {
        if (items.TryGetValue(id, out T? item))
        {
            items[id] = update(item);
        }
    }
}
