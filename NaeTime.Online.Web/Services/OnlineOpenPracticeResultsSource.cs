using NaeTime.Online.Web.Domain;
using NaeTime.Query.Abstractions.Models;
using NaeTime.Statistics.Pages;

namespace NaeTime.Online.Web.Services;

/// <summary>
/// NaeTime Online's data for the shared open practice results pages. Results are identified by a club session's id, for the timing its
/// device synced, or by a club track's id, for every session flown on the track put together as if it were one.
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

    /// <summary>The club session and its club, with the link its results come from (null when nothing is timing it).</summary>
    public (ClubSessionView Session, ClubView Club)? GetClubSession(Guid sessionId)
        => _directory.GetSession(sessionId) is ClubSessionView session && _directory.GetClub(session.ClubId) is ClubView club ? (session, club) : null;

    /// <summary>The club track and its club.</summary>
    public (ClubTrackView Track, ClubView Club)? GetClubTrack(Guid trackId)
        => _directory.GetTrack(trackId) is ClubTrackView track && _directory.GetClub(track.ClubId) is ClubView club ? (track, club) : null;

    public Task<OpenPracticeSession?> GetSession(Guid sessionId)
    {
        if (GetLink(sessionId) is SessionLinkView link)
        {
            return Task.FromResult(GetLiveSession(link));
        }
        if (_directory.GetTrack(sessionId) is not ClubTrackView track)
        {
            return Task.FromResult<OpenPracticeSession?>(null);
        }

        List<OpenPracticeSession> sessions = GetTrackLinks(track).Select(GetLiveSession).OfType<OpenPracticeSession>().ToList();
        if (sessions.Count == 0)
        {
            return Task.FromResult<OpenPracticeSession?>(null);
        }
        // Everyone who flew any of the sessions, in the order they first did.
        List<Guid> pilots = sessions.SelectMany(x => x.AttendingPilots).Distinct().ToList();
        return Task.FromResult<OpenPracticeSession?>(new OpenPracticeSession(track.Id, track.Name, track.TrackId, sessions.Any(x => x.IsActive), null, null, pilots, []));
    }

    public Task<IEnumerable<Pilot>> GetPilots(Guid sessionId)
    {
        if (GetLink(sessionId) is SessionLinkView link)
        {
            return Task.FromResult<IEnumerable<Pilot>>(_timing.GetPilots(link.LinkId));
        }
        if (_directory.GetTrack(sessionId) is not ClubTrackView track)
        {
            return Task.FromResult<IEnumerable<Pilot>>([]);
        }
        // Each pilot as the latest session has them.
        Dictionary<Guid, Pilot> pilots = [];
        foreach (SessionLinkView trackLink in GetTrackLinks(track))
        {
            foreach (Pilot pilot in _timing.GetPilots(trackLink.LinkId))
            {
                pilots[pilot.Id] = pilot;
            }
        }
        return Task.FromResult<IEnumerable<Pilot>>(pilots.Values.ToList());
    }

    public SessionTimingInformation? GetSessionTiming(Guid sessionId)
    {
        if (GetLink(sessionId) is SessionLinkView link)
        {
            return _timing.GetTiming(link.LinkId);
        }
        return _directory.GetTrack(sessionId) is ClubTrackView track ? GetTrackTiming(track) : null;
    }

    public IReadOnlyList<OpenPracticeRace>? GetSessionRaces(Guid sessionId)
    {
        if (GetLink(sessionId) is SessionLinkView link)
        {
            return _timing.GetRaces(link.LinkId);
        }
        if (_directory.GetTrack(sessionId) is not ClubTrackView track)
        {
            return null;
        }
        List<IReadOnlyList<OpenPracticeRace>> races = GetTrackLinks(track).Select(x => _timing.GetRaces(x.LinkId)).OfType<IReadOnlyList<OpenPracticeRace>>().ToList();
        return races.Count == 0 ? null : races.SelectMany(x => x).OrderBy(x => x.StartUtcTime).ToList();
    }

    public string GetSessionResultsHref(Guid sessionId) => IsTrack(sessionId) ? $"/tracks/{sessionId}/results" : $"/sessions/{sessionId}/results";
    public string GetPilotResultsHref(Guid sessionId, Guid pilotId) => IsTrack(sessionId) ? $"/tracks/{sessionId}/pilot/{pilotId}" : $"/sessions/{sessionId}/pilot/{pilotId}";

    /// <summary>Times are shown in the club's time zone, where the session was flown.</summary>
    public DateTime ToDisplayTime(Guid sessionId, DateTime utcTime)
        => ClubTime.ToClubTime(utcTime, (GetClubSession(sessionId)?.Club ?? GetClubTrack(sessionId)?.Club)?.TimeZoneId);

    private bool IsTrack(Guid id) => _directory.GetSession(id) == null && _directory.GetTrack(id) != null;

    private SessionLinkView? GetLink(Guid sessionId) => GetClubSession(sessionId)?.Session.Link;

    private OpenPracticeSession? GetLiveSession(SessionLinkView link)
        // Only shown as live while the device is still syncing, in case it went offline with the session active.
        => _timing.GetSession(link.LinkId) is OpenPracticeSession session ? session with { IsActive = session.IsActive && link.IsLive(DateTime.UtcNow) } : null;

    /// <summary>The links of the sessions flown on the track that are being timed, in the order they were flown.</summary>
    private IReadOnlyList<SessionLinkView> GetTrackLinks(ClubTrackView track)
        => _directory.GetSessionsOnTrack(track).Select(x => x.Link).OfType<SessionLinkView>().ToList();

    /// <summary>
    /// Every session on the track's timing put together, pilot by pilot: their laps from each session (consecutive laps never run
    /// from one session into the next), and their best for each number of laps in a row from any of them.
    /// </summary>
    private SessionTimingInformation? GetTrackTiming(ClubTrackView track)
    {
        List<SessionTimingInformation> sessions = GetTrackLinks(track).Select(x => _timing.GetTiming(x.LinkId)).OfType<SessionTimingInformation>().ToList();
        if (sessions.Count == 0)
        {
            return null;
        }

        Dictionary<Guid, (List<TimingMoment> Moments, Dictionary<Guid, Detection> Detections, List<IEnumerable<OpenPracticeLap>> LapGroups,
            Dictionary<uint, OpenPracticeLapRecord> Records, Guid? LastLapGateDetectionId)> pilots = [];
        foreach (SessionTimingInformation session in sessions)
        {
            foreach ((Guid pilotId, IDictionary<Guid, Detection> detections) in session.PilotDetections)
            {
                if (!pilots.TryGetValue(pilotId, out var pilot))
                {
                    pilot = ([], [], [], [], null);
                }
                if (session.Moments.TryGetValue(pilotId, out IEnumerable<TimingMoment>? moments))
                {
                    pilot.Moments.AddRange(moments);
                }
                foreach ((Guid detectionId, Detection detection) in detections)
                {
                    pilot.Detections[detectionId] = detection;
                }
                if (session.PilotLapGroups.TryGetValue(pilotId, out IEnumerable<IEnumerable<OpenPracticeLap>>? groups))
                {
                    pilot.LapGroups.AddRange(groups);
                }
                if (session.PilotLapRecords.TryGetValue(pilotId, out IDictionary<uint, OpenPracticeLapRecord>? records))
                {
                    foreach ((uint lapCount, OpenPracticeLapRecord record) in records)
                    {
                        if (!pilot.Records.TryGetValue(lapCount, out OpenPracticeLapRecord? best) || record.Record < best.Record)
                        {
                            pilot.Records[lapCount] = record;
                        }
                    }
                }
                if (session.PilotLastLapGateDetections?.TryGetValue(pilotId, out Guid last) == true)
                {
                    pilot.LastLapGateDetectionId = last;
                }
                pilots[pilotId] = pilot;
            }
        }

        return LapTimingCalculations.CombinePilotTiming(pilots.Select(x => KeyValuePair.Create(x.Key,
            new SessionPilotTimingInfo(x.Value.Moments, x.Value.Detections, x.Value.LapGroups, x.Value.Records, x.Value.LastLapGateDetectionId))));
    }

    private void OnTimingChanged(Guid linkId, OpenPracticeResultsData data)
    {
        if (Changed == null || _directory.GetSessionByLink(linkId) is not ClubSessionView session)
        {
            return;
        }
        Changed.Invoke(new OpenPracticeResultsChange(session.Id, data));
        if (_directory.GetTrack(session) is ClubTrackView track)
        {
            Changed.Invoke(new OpenPracticeResultsChange(track.Id, data));
        }
    }

    public void Dispose() => _timing.Changed -= OnTimingChanged;
}
