using NaeTime.Online.Web.Domain;
using NaeTime.Query.Abstractions.Models;
using NaeTime.Statistics.Pages;

namespace NaeTime.Online.Web.Services;

/// <summary>
/// NaeTime Online's data for the shared open practice results pages: a club session's results are its linked client session's, as
/// synced from the device. Sessions are identified by the club session's id.
/// </summary>
public sealed class OnlineOpenPracticeResultsSource : IOpenPracticeResultsSource, IDisposable
{
    private readonly ClubDirectoryProjection _directory;
    private readonly LinkedTimingProjection _timing;

    public event Action<OpenPracticeResultsChange>? Changed;

    public OnlineOpenPracticeResultsSource(ClubDirectoryProjection directory, LinkedTimingProjection timing)
    {
        _directory = directory;
        _timing = timing;
        _timing.Changed += OnTimingChanged;
    }

    /// <summary>The club session and its club, with the link its results come from (null when nothing is linked).</summary>
    public (ClubSessionView Session, ClubView Club)? GetClubSession(Guid sessionId)
        => _directory.GetSession(sessionId) is ClubSessionView session && _directory.GetClub(session.ClubId) is ClubView club ? (session, club) : null;

    public Task<OpenPracticeSession?> GetSession(Guid sessionId)
    {
        if (GetLink(sessionId) is not SessionLinkView link || _timing.GetSession(link.LinkId) is not OpenPracticeSession session)
        {
            return Task.FromResult<OpenPracticeSession?>(null);
        }
        // Only shown as live while the device is still syncing, in case it went offline with the session active.
        return Task.FromResult<OpenPracticeSession?>(session with { IsActive = session.IsActive && link.IsLive(DateTime.UtcNow) });
    }

    public Task<IEnumerable<Pilot>> GetPilots(Guid sessionId)
        => Task.FromResult<IEnumerable<Pilot>>(GetLink(sessionId) is SessionLinkView link ? _timing.GetPilots(link.LinkId) : []);

    public SessionTimingInformation? GetSessionTiming(Guid sessionId) => GetLink(sessionId) is SessionLinkView link ? _timing.GetTiming(link.LinkId) : null;

    public IReadOnlyList<OpenPracticeRace>? GetSessionRaces(Guid sessionId) => GetLink(sessionId) is SessionLinkView link ? _timing.GetRaces(link.LinkId) : null;

    public string GetSessionResultsHref(Guid sessionId) => $"/sessions/{sessionId}/results";
    public string GetPilotResultsHref(Guid sessionId, Guid pilotId) => $"/sessions/{sessionId}/pilot/{pilotId}";

    /// <summary>Times are shown in the club's time zone, where the session was flown.</summary>
    public DateTime ToDisplayTime(Guid sessionId, DateTime utcTime) => ClubTime.ToClubTime(utcTime, GetClubSession(sessionId)?.Club.TimeZoneId);

    private SessionLinkView? GetLink(Guid sessionId)
    {
        return GetClubSession(sessionId)?.Session.Link;
    }

    private void OnTimingChanged(Guid linkId, OpenPracticeResultsData data)
    {
        if (Changed != null && _directory.GetSessionByLink(linkId) is ClubSessionView session)
        {
            Changed.Invoke(new OpenPracticeResultsChange(session.Id, data));
        }
    }

    public void Dispose() => _timing.Changed -= OnTimingChanged;
}
