using System.Collections.Concurrent;

namespace NaeTime.Online.Web.Domain;

public record ClubView(Guid Id, string Name, string Slug, string? Description, string TimeZoneId, DateTime CreatedUtc, IReadOnlyDictionary<string, string> Organisers)
{
    public bool IsOrganiser(string? userId) => userId != null && Organisers.ContainsKey(userId);
}

/// <param name="LastSyncUtc">When the device last synced timing (to within <see cref="LinkedSession.SyncMarkerInterval"/>); null until it has.</param>
public record SessionLinkView(Guid LinkId, Guid ClientSessionId, string ClientSessionName, string? DeviceName, DateTime LinkedUtc, DateTime? LastSyncUtc)
{
    /// <summary>The device synced recently, so the session is probably being flown right now.</summary>
    public bool IsLive(DateTime utcNow) => LastSyncUtc.HasValue && utcNow - LastSyncUtc.Value < TimeSpan.FromMinutes(5);
}

public record ClubSessionView(Guid Id, Guid ClubId, string Name, DateTime StartsUtc, string? Location, string? Description, bool IsCancelled, SessionLinkView? Link);

/// <summary>Every club and club session, for the site's pages. Kept up to date from the event store.</summary>
public class ClubDirectoryProjection
{
    private readonly ConcurrentDictionary<Guid, ClubView> _clubs = new();
    private readonly ConcurrentDictionary<Guid, ClubSessionView> _sessions = new();
    // linkId -> sessionId, including old links so their late uploads can be ignored
    private readonly ConcurrentDictionary<Guid, Guid> _links = new();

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
        => _sessions[scheduled.SessionId] = new ClubSessionView(scheduled.SessionId, scheduled.ClubId, scheduled.Name, scheduled.StartsUtc, scheduled.Location, scheduled.Description, false, null);

    private void When(ClubSessionDetailsChanged changed)
        => Update(_sessions, changed.SessionId, session => session with { Name = changed.Name, StartsUtc = changed.StartsUtc, Location = changed.Location, Description = changed.Description });

    private void When(ClubSessionCancelled cancelled) => Update(_sessions, cancelled.SessionId, session => session with { IsCancelled = true });

    private void When(ClubSessionLinked linked)
    {
        _links[linked.LinkId] = linked.SessionId;
        Update(_sessions, linked.SessionId, session => session with
        {
            Link = new SessionLinkView(linked.LinkId, linked.ClientSessionId, linked.ClientSessionName, linked.DeviceName, linked.LinkedUtc, null),
        });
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

    private static void Update<T>(ConcurrentDictionary<Guid, T> items, Guid id, Func<T, T> update)
    {
        if (items.TryGetValue(id, out T? item))
        {
            items[id] = update(item);
        }
    }
}
