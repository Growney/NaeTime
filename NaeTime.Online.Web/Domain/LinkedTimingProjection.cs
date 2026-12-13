using NaeTime.Query.Abstractions.Models;
using NaeTime.Statistics.Pages;

namespace NaeTime.Online.Web.Domain;

/// <summary>
/// Every linked client session's results, put together from what was synced in the same shape the client's own pages use, so the
/// shared results pages show the same thing online. Raises <see cref="Changed"/> as timing comes in, so open pages update live.
/// </summary>
public class LinkedTimingProjection
{
    private sealed class PilotState
    {
        public Dictionary<Guid, Detection> Detections { get; } = new();
        public Dictionary<(Guid Start, Guid End), LinkedLap> Laps { get; } = new();
        public List<TimingMoment> Moments { get; } = new();
        public Guid? LastLapGateDetectionId { get; set; }
    }

    private sealed class LinkState(Guid clientSessionId)
    {
        public Guid ClientSessionId { get; } = clientSessionId;
        public string Name { get; set; } = string.Empty;
        public Guid TrackId { get; set; }
        public TimeSpan? MinimumLapTime { get; set; }
        public TimeSpan? MaximumLapTime { get; set; }
        public bool IsActive { get; set; }
        public SortedDictionary<byte, LinkedLane> Lanes { get; } = new();
        public List<Guid> AttendingPilots { get; } = new();
        public Dictionary<Guid, LinkedPilot> Pilots { get; } = new();
        public Dictionary<Guid, OpenPracticeRace> Races { get; } = new();
        public Dictionary<Guid, PilotState> PilotTiming { get; } = new();
        public bool HasDetails { get; set; }

        // Worked out when first asked for after a change.
        public SessionTimingInformation? Timing { get; set; }
        public IReadOnlyList<OpenPracticeRace>? OrderedRaces { get; set; }
    }

    private readonly Dictionary<Guid, LinkState> _links = new();
    private readonly Lock _lock = new();

    /// <summary>A link's data changed. Raised on the projection's thread, so handlers should be quick.</summary>
    public event Action<Guid, OpenPracticeResultsData>? Changed;

    /// <summary>The synced client session, or null until the device has synced it.</summary>
    public OpenPracticeSession? GetSession(Guid linkId)
    {
        lock (_lock)
        {
            if (!_links.TryGetValue(linkId, out LinkState? link) || !link.HasDetails)
            {
                return null;
            }
            return new OpenPracticeSession(link.ClientSessionId, link.Name, link.TrackId, link.IsActive, link.MinimumLapTime, link.MaximumLapTime,
                link.AttendingPilots.ToList(),
                link.Lanes.Values.Select(x => new OpenPracticeLane(x.Lane, x.PilotId, x.IsEnabled, x.BandId, x.FrequencyInMHz)).ToList());
        }
    }

    public IReadOnlyList<Pilot> GetPilots(Guid linkId)
    {
        lock (_lock)
        {
            return _links.TryGetValue(linkId, out LinkState? link)
                ? link.Pilots.Values.Select(x => new Pilot(x.Id, x.Firstname, x.Lastname, x.Callsign, false, x.Colour)).ToList()
                : [];
        }
    }

    public SessionTimingInformation? GetTiming(Guid linkId)
    {
        lock (_lock)
        {
            if (!_links.TryGetValue(linkId, out LinkState? link) || !link.HasDetails)
            {
                return null;
            }
            return link.Timing ??= LapTimingCalculations.CombinePilotTiming(
                link.PilotTiming.Select(x => KeyValuePair.Create(x.Key, BuildPilotTiming(link, x.Key, x.Value))).ToList());
        }
    }

    /// <summary>The links with a pilot matched to the online pilot, and who that pilot is in each, for the online pilot's own results.</summary>
    public IReadOnlyList<(Guid LinkId, Guid PilotId)> FindPilotsMatchedTo(Guid onlinePilotId)
    {
        lock (_lock)
        {
            return _links
                .SelectMany(link => link.Value.Pilots.Values.Where(x => x.OnlinePilotId == onlinePilotId).Select(x => (link.Key, x.Id)))
                .ToList();
        }
    }

    /// <summary>The pilots the link has timing for.</summary>
    public IReadOnlyList<Guid> GetTimedPilots(Guid linkId)
    {
        lock (_lock)
        {
            return _links.TryGetValue(linkId, out LinkState? link) ? link.PilotTiming.Keys.ToList() : [];
        }
    }

    public IReadOnlyList<OpenPracticeRace>? GetRaces(Guid linkId)
    {
        lock (_lock)
        {
            if (!_links.TryGetValue(linkId, out LinkState? link) || !link.HasDetails)
            {
                return null;
            }
            return link.OrderedRaces ??= link.Races.Values.OrderBy(x => x.StartUtcTime).ToList();
        }
    }

    /// <summary>The pilot's timing as the client's timing projection gives it, with their runs and records worked out from their laps.</summary>
    private static SessionPilotTimingInfo BuildPilotTiming(LinkState link, Guid pilotId, PilotState pilot)
    {
        Dictionary<Guid, Detection> detections = new(pilot.Detections);
        List<OpenPracticeLap> laps = new();
        foreach (LinkedLap lap in pilot.Laps.Values)
        {
            if (detections.TryGetValue(lap.StartDetectionId, out Detection? start) && detections.TryGetValue(lap.EndDetectionId, out Detection? end))
            {
                laps.Add(new OpenPracticeLap(link.ClientSessionId, link.TrackId, pilotId, start, end, lap.Duration, lap.Splits));
            }
        }

        IEnumerable<IEnumerable<OpenPracticeLap>> lapGroups = LapTimingCalculations.GetConsecutiveLapGroups(laps).Select(x => (IEnumerable<OpenPracticeLap>)x.ToList()).ToList();
        IDictionary<uint, OpenPracticeLapRecord> records = LapTimingCalculations.GetPilotRecords(link.ClientSessionId, link.TrackId, pilotId, lapGroups);
        return new SessionPilotTimingInfo(pilot.Moments.ToList(), detections, lapGroups, records, pilot.LastLapGateDetectionId);
    }

    private void Update(Guid linkId, OpenPracticeResultsData data, Action<LinkState> update)
    {
        lock (_lock)
        {
            if (!_links.TryGetValue(linkId, out LinkState? link))
            {
                return;
            }
            update(link);
            if ((data & OpenPracticeResultsData.Timing) != 0)
            {
                link.Timing = null;
            }
            if ((data & OpenPracticeResultsData.Races) != 0)
            {
                link.OrderedRaces = null;
            }
        }
        Changed?.Invoke(linkId, data);
    }

    private void UpdatePilot(Guid linkId, Guid pilotId, Action<PilotState> update)
        => Update(linkId, OpenPracticeResultsData.Timing, link =>
        {
            if (!link.PilotTiming.TryGetValue(pilotId, out PilotState? pilot))
            {
                link.PilotTiming[pilotId] = pilot = new PilotState();
            }
            update(pilot);
        });

    private void When(LinkedSessionStarted started)
    {
        lock (_lock)
        {
            _links[started.LinkId] = new LinkState(started.ClientSessionId);
        }
    }

    private void When(LinkedSessionDetailsChanged changed) => Update(changed.LinkId, OpenPracticeResultsData.Session | OpenPracticeResultsData.Timing, link =>
    {
        link.Name = changed.Name;
        link.TrackId = changed.TrackId;
        link.MinimumLapTime = changed.MinimumLapTime;
        link.MaximumLapTime = changed.MaximumLapTime;
        link.HasDetails = true;
    });

    private void When(LinkedSessionActivated activated) => Update(activated.LinkId, OpenPracticeResultsData.Session, link => link.IsActive = true);
    private void When(LinkedSessionDeactivated deactivated) => Update(deactivated.LinkId, OpenPracticeResultsData.Session, link => link.IsActive = false);
    private void When(LinkedSessionLaneChanged changed) => Update(changed.LinkId, OpenPracticeResultsData.Session, link => link.Lanes[changed.Lane.Lane] = changed.Lane);
    private void When(LinkedSessionLaneRemoved removed) => Update(removed.LinkId, OpenPracticeResultsData.Session, link => link.Lanes.Remove(removed.Lane));

    private void When(LinkedSessionPilotAttended attended) => Update(attended.LinkId, OpenPracticeResultsData.Session, link =>
    {
        if (!link.AttendingPilots.Contains(attended.PilotId))
        {
            link.AttendingPilots.Add(attended.PilotId);
        }
    });

    private void When(LinkedSessionPilotLeft left) => Update(left.LinkId, OpenPracticeResultsData.Session, link => link.AttendingPilots.Remove(left.PilotId));
    private void When(LinkedPilotDetailsChanged changed) => Update(changed.LinkId, OpenPracticeResultsData.Pilots, link => link.Pilots[changed.Pilot.Id] = changed.Pilot);
    private void When(LinkedRaceChanged changed) => Update(changed.LinkId, OpenPracticeResultsData.Races, link => link.Races[changed.Race.RaceId] = changed.Race);
    private void When(LinkedRaceRemoved removed) => Update(removed.LinkId, OpenPracticeResultsData.Races, link => link.Races.Remove(removed.RaceId));

    private void When(LinkedDetectionRecorded recorded) => UpdatePilot(recorded.LinkId, recorded.PilotId, pilot => pilot.Detections[recorded.Detection.Id] = recorded.Detection);
    private void When(LinkedDetectionChanged changed) => UpdatePilot(changed.LinkId, changed.PilotId, pilot => pilot.Detections[changed.Detection.Id] = changed.Detection);
    private void When(LinkedDetectionRemoved removed) => UpdatePilot(removed.LinkId, removed.PilotId, pilot => pilot.Detections.Remove(removed.DetectionId));
    private void When(LinkedLapRecorded recorded) => UpdatePilot(recorded.LinkId, recorded.PilotId, pilot => pilot.Laps[(recorded.Lap.StartDetectionId, recorded.Lap.EndDetectionId)] = recorded.Lap);
    private void When(LinkedLapChanged changed) => UpdatePilot(changed.LinkId, changed.PilotId, pilot => pilot.Laps[(changed.Lap.StartDetectionId, changed.Lap.EndDetectionId)] = changed.Lap);
    private void When(LinkedLapRemoved removed) => UpdatePilot(removed.LinkId, removed.PilotId, pilot => pilot.Laps.Remove((removed.StartDetectionId, removed.EndDetectionId)));

    private void When(LinkedTimingMomentsChanged changed) => UpdatePilot(changed.LinkId, changed.PilotId, pilot =>
    {
        pilot.Moments.RemoveRange(changed.From, pilot.Moments.Count - changed.From);
        pilot.Moments.AddRange(changed.Moments);
    });

    private void When(LinkedPilotTimingCleared cleared) => Update(cleared.LinkId, OpenPracticeResultsData.Timing, link => link.PilotTiming.Remove(cleared.PilotId));

    private void When(LinkedLastLapGateDetectionChanged changed) => UpdatePilot(changed.LinkId, changed.PilotId, pilot => pilot.LastLapGateDetectionId = changed.DetectionId);
}
