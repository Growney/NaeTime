using EventDbLite.Aggregates;
using NaeTime.Query.Abstractions.Models;
using System.Text.Json;

namespace NaeTime.Online.Web.Domain;

/// <summary>
/// A linked client session as synced from the device: its details, lanes, pilots and races. Its id is the link's. Each change is only
/// recorded when it's different to what's already here, so the device can send a change again safely.
/// </summary>
public class LinkedSession : AggregateRoot<Guid>
{
    /// <summary>How often a sync is recorded, which is all "last synced" needs.</summary>
    public static readonly TimeSpan SyncMarkerInterval = TimeSpan.FromSeconds(30);
    public const int MaxNameLength = 200;
    public const int MaxPilots = 1000;
    public const int MaxRaces = 1000;
    public const int MaxTracks = 100;

    private string? _name;
    private Guid _trackId;
    private TimeSpan? _minimumLapTime;
    private TimeSpan? _maximumLapTime;
    private bool _isActive;
    private readonly Dictionary<byte, LinkedLane> _lanes = new();
    private readonly HashSet<Guid> _attendingPilots = new();
    private readonly Dictionary<Guid, LinkedPilot> _pilots = new();
    // Races as JSON, as their lists don't compare by value.
    private readonly Dictionary<Guid, string> _races = new();
    private readonly Dictionary<Guid, string?> _tracks = new();
    private DateTime? _lastSyncMarkerUtc;

    public Guid ClientSessionId { get; private set; }

    /// <summary>The sync the device's events belong to: a new one starts each time it sends a snapshot. Empty until the first.</summary>
    public Guid SyncEpoch { get; private set; }

    /// <summary>The sequence number of the next event expected in <see cref="SyncEpoch"/>: every one before it has been applied.</summary>
    public long NextSequence { get; private set; }

    public LinkedSession()
    {
    }

    public LinkedSession(Guid linkId, Guid clientSessionId)
    {
        Raise(new LinkedSessionStarted(linkId, clientSessionId));
    }

    public void ChangeDetails(string name, Guid trackId, TimeSpan? minimumLapTime, TimeSpan? maximumLapTime)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > MaxNameLength)
        {
            throw new ArgumentException($"A session name must be 1 to {MaxNameLength} characters.", nameof(name));
        }
        if (name != _name || trackId != _trackId || minimumLapTime != _minimumLapTime || maximumLapTime != _maximumLapTime)
        {
            Raise(new LinkedSessionDetailsChanged(Id, name, trackId, minimumLapTime, maximumLapTime));
        }
    }

    public void Activate()
    {
        if (!_isActive)
        {
            Raise(new LinkedSessionActivated(Id));
        }
    }

    public void Deactivate()
    {
        if (_isActive)
        {
            Raise(new LinkedSessionDeactivated(Id));
        }
    }

    public void ChangeLane(LinkedLane lane)
    {
        if (!_lanes.TryGetValue(lane.Lane, out LinkedLane? current) || current != lane)
        {
            Raise(new LinkedSessionLaneChanged(Id, lane));
        }
    }

    public void PilotAttended(Guid pilotId)
    {
        if (!_attendingPilots.Contains(pilotId))
        {
            Raise(new LinkedSessionPilotAttended(Id, pilotId));
        }
    }

    public void PilotLeft(Guid pilotId)
    {
        if (_attendingPilots.Contains(pilotId))
        {
            Raise(new LinkedSessionPilotLeft(Id, pilotId));
        }
    }

    public void ChangePilotDetails(LinkedPilot pilot)
    {
        if (_pilots.TryGetValue(pilot.Id, out LinkedPilot? current))
        {
            if (current == pilot)
            {
                return;
            }
        }
        else if (_pilots.Count >= MaxPilots)
        {
            throw new ArgumentException($"A session can have at most {MaxPilots} pilots.");
        }
        Raise(new LinkedPilotDetailsChanged(Id, pilot));
    }

    public void ChangeRace(OpenPracticeRace race)
    {
        if (race.SessionId != ClientSessionId)
        {
            throw new ArgumentException("That race is from another session.");
        }
        string json = JsonSerializer.Serialize(race);
        if (_races.TryGetValue(race.RaceId, out string? current))
        {
            if (current == json)
            {
                return;
            }
        }
        else if (_races.Count >= MaxRaces)
        {
            throw new ArgumentException($"A session can have at most {MaxRaces} races.");
        }
        Raise(new LinkedRaceChanged(Id, race));
    }

    /// <summary>
    /// Records one of the device's tracks' details. The device sends them for every track that's renamed, so past
    /// <see cref="MaxTracks"/> new ones are ignored rather than refused.
    /// </summary>
    public void ChangeTrackDetails(Guid trackId, string? name)
    {
        name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        if (name?.Length > MaxNameLength)
        {
            name = name[..MaxNameLength];
        }
        if (_tracks.TryGetValue(trackId, out string? current))
        {
            if (current == name)
            {
                return;
            }
        }
        else if (_tracks.Count >= MaxTracks)
        {
            return;
        }
        Raise(new LinkedTrackDetailsChanged(Id, trackId, name));
    }

    /// <summary>
    /// Makes the session match the device's snapshot of it, recording only what's different: lanes, attendance and races it no longer
    /// has are removed. Pilots' and tracks' details are kept, as they're only what's shown of them.
    /// </summary>
    public void ReplaceWith(LinkedSessionSnapshot snapshot)
    {
        if (snapshot.Details is LinkedSessionSnapshot.SessionDetails details)
        {
            ChangeDetails(details.Name, details.TrackId, details.MinimumLapTime, details.MaximumLapTime);
        }
        foreach ((Guid trackId, string? name) in snapshot.Tracks)
        {
            ChangeTrackDetails(trackId, name);
        }
        if (snapshot.IsActive)
        {
            Activate();
        }
        else
        {
            Deactivate();
        }

        foreach (byte lane in _lanes.Keys.Where(x => !snapshot.Lanes.ContainsKey(x)).ToList())
        {
            Raise(new LinkedSessionLaneRemoved(Id, lane));
        }
        foreach (LinkedLane lane in snapshot.Lanes.Values)
        {
            ChangeLane(lane);
        }

        foreach (Guid pilotId in _attendingPilots.Where(x => !snapshot.AttendingPilots.Contains(x)).ToList())
        {
            Raise(new LinkedSessionPilotLeft(Id, pilotId));
        }
        foreach (Guid pilotId in snapshot.AttendingPilots)
        {
            PilotAttended(pilotId);
        }

        foreach (LinkedPilot pilot in snapshot.Pilots.Values)
        {
            ChangePilotDetails(pilot);
        }

        foreach (Guid raceId in _races.Keys.Where(x => !snapshot.Races.ContainsKey(x)).ToList())
        {
            Raise(new LinkedRaceRemoved(Id, raceId));
        }
        foreach (OpenPracticeRace race in snapshot.Races.Values)
        {
            ChangeRace(race);
        }
    }

    /// <summary>Records how far through the device's events NaeTime Online is, so a batch sent again is ignored and a gap is noticed.</summary>
    public void RecordSyncPosition(Guid epoch, long nextSequence)
    {
        if (epoch != SyncEpoch || nextSequence != NextSequence)
        {
            Raise(new LinkedSyncPositionChanged(Id, epoch, nextSequence));
        }
    }

    /// <summary>Records that the device synced, unless that was recorded recently.</summary>
    public void RecordSync(DateTime utcNow)
    {
        if (_lastSyncMarkerUtc == null || utcNow - _lastSyncMarkerUtc.Value >= SyncMarkerInterval)
        {
            Raise(new LinkedSessionSynced(Id, utcNow));
        }
    }

    private void When(LinkedSessionStarted started)
    {
        Id = started.LinkId;
        ClientSessionId = started.ClientSessionId;
    }

    private void When(LinkedSessionDetailsChanged changed)
    {
        _name = changed.Name;
        _trackId = changed.TrackId;
        _minimumLapTime = changed.MinimumLapTime;
        _maximumLapTime = changed.MaximumLapTime;
    }

    private void When(LinkedSessionActivated _) => _isActive = true;
    private void When(LinkedSessionDeactivated _) => _isActive = false;
    private void When(LinkedSessionLaneChanged changed) => _lanes[changed.Lane.Lane] = changed.Lane;
    private void When(LinkedSessionLaneRemoved removed) => _lanes.Remove(removed.Lane);
    private void When(LinkedSessionPilotAttended attended) => _attendingPilots.Add(attended.PilotId);
    private void When(LinkedSessionPilotLeft left) => _attendingPilots.Remove(left.PilotId);
    private void When(LinkedPilotDetailsChanged changed) => _pilots[changed.Pilot.Id] = changed.Pilot;
    private void When(LinkedRaceChanged changed) => _races[changed.Race.RaceId] = JsonSerializer.Serialize(changed.Race);
    private void When(LinkedRaceRemoved removed) => _races.Remove(removed.RaceId);
    private void When(LinkedSessionSynced synced) => _lastSyncMarkerUtc = synced.SyncedUtc;
    private void When(LinkedTrackDetailsChanged changed) => _tracks[changed.TrackId] = changed.Name;

    private void When(LinkedSyncPositionChanged changed)
    {
        SyncEpoch = changed.Epoch;
        NextSequence = changed.NextSequence;
    }
}
