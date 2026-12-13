using NaeTime.Events.Integration;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Online.Web.Domain;

/// <summary>
/// A linked session as the device has it now, put together from a snapshot it synced: the events that describe the session as if each
/// part of it had just been recorded. <see cref="LinkedSession.ReplaceWith"/> and <see cref="LinkedPilotTiming.ReplaceWith"/> then
/// record only what's different to what's already here, so starting a link again doesn't clear and refill the results people see.
/// </summary>
public sealed class LinkedSessionSnapshot
{
    public record SessionDetails(string Name, Guid TrackId, TimeSpan? MinimumLapTime, TimeSpan? MaximumLapTime);

    public SessionDetails? Details { get; private set; }
    public bool IsActive { get; private set; }
    public Dictionary<byte, LinkedLane> Lanes { get; } = new();
    public List<Guid> AttendingPilots { get; } = new();
    public Dictionary<Guid, LinkedPilot> Pilots { get; } = new();
    public Dictionary<Guid, OpenPracticeRace> Races { get; } = new();
    /// <summary>The device's tracks' names, by track.</summary>
    public Dictionary<Guid, string?> Tracks { get; } = new();
    public Dictionary<Guid, LinkedPilotTimingSnapshot> PilotTiming { get; } = new();

    /// <summary>The session the events describe. They must already have been checked to be about the linked session.</summary>
    /// <exception cref="ArgumentException">The events don't describe a whole session.</exception>
    public static LinkedSessionSnapshot From(IEnumerable<object> events)
    {
        LinkedSessionSnapshot snapshot = new();
        foreach (object @event in events)
        {
            snapshot.Apply(@event);
        }
        if (snapshot.Details == null)
        {
            throw new ArgumentException("A snapshot must have the session's details.");
        }
        // Checked here, not left to the pilots' timing to refuse as out of step: a wrong snapshot would just be sent again.
        if (snapshot.PilotTiming.Values.Any(pilot => pilot.Laps.Keys.Any(x => !pilot.Detections.ContainsKey(x.Start) || !pilot.Detections.ContainsKey(x.End))))
        {
            throw new ArgumentException("A snapshot has a lap between detections it doesn't have.");
        }
        return snapshot;
    }

    private LinkedPilotTimingSnapshot Pilot(Guid pilotId)
    {
        if (!PilotTiming.TryGetValue(pilotId, out LinkedPilotTimingSnapshot? pilot))
        {
            PilotTiming[pilotId] = pilot = new LinkedPilotTimingSnapshot();
        }
        return pilot;
    }

    private void Apply(object @event)
    {
        switch (@event)
        {
            case SessionDetailsChanged x:
                Details = new SessionDetails(x.Name, x.TrackId, x.MinimumLapTime, x.MaximumLapTime);
                break;
            case SessionActivated:
                IsActive = true;
                break;
            case SessionDeactivated:
                IsActive = false;
                break;
            case SessionLaneChanged x:
                Lanes[x.Lane] = new LinkedLane(x.Lane, x.PilotId, x.IsEnabled, x.BandId, x.FrequencyInMHz);
                break;
            case SessionPilotAttended x:
                if (!AttendingPilots.Contains(x.PilotId))
                {
                    AttendingPilots.Add(x.PilotId);
                }
                break;
            case SessionPilotLeft x:
                AttendingPilots.Remove(x.PilotId);
                break;
            case PilotDetailsChanged x:
                Pilots[x.PilotId] = LinkedPilotFrom(x);
                break;
            case RaceChanged x:
                Races[x.Race.RaceId] = x.Race;
                break;
            case TrackDetailsChanged x:
                Tracks[x.TrackId] = x.Name;
                break;
            case PilotDetectionRecorded x:
                Pilot(x.PilotId).Detections[x.Detection.Id] = x.Detection;
                break;
            case PilotDetectionChanged x:
                Pilot(x.PilotId).Detections[x.Detection.Id] = x.Detection;
                break;
            case PilotDetectionRemoved x:
                Pilot(x.PilotId).Detections.Remove(x.DetectionId);
                break;
            case PilotLapRecorded x:
                Pilot(x.PilotId).Laps[(x.Lap.StartDetectionId, x.Lap.EndDetectionId)] = ToLap(x.Lap);
                break;
            case PilotLapChanged x:
                Pilot(x.PilotId).Laps[(x.Lap.StartDetectionId, x.Lap.EndDetectionId)] = ToLap(x.Lap);
                break;
            case PilotLapRemoved x:
                Pilot(x.PilotId).Laps.Remove((x.StartDetectionId, x.EndDetectionId));
                break;
            case PilotTimingMomentsChanged x:
                List<TimingMoment> moments = Pilot(x.PilotId).Moments;
                if (x.From < 0 || x.From > moments.Count)
                {
                    throw new ArgumentException("A snapshot changed timing moments after ones it doesn't have.");
                }
                moments.RemoveRange(x.From, moments.Count - x.From);
                moments.AddRange(x.Moments);
                break;
            case PilotsMostRecentDetectionChanged x:
                Pilot(x.PilotId).LastLapGateDetectionId = x.DetectionId;
                break;
            case PilotsMostRecentDetectionCleared x:
                Pilot(x.PilotId).LastLapGateDetectionId = null;
                break;
        }
    }

    public static LinkedLap ToLap(TimedLap lap) => new(lap.StartDetectionId, lap.EndDetectionId, lap.Duration, lap.Splits);

    public static LinkedPilot LinkedPilotFrom(PilotDetailsChanged x) => new(x.PilotId, x.Firstname, x.Lastname, x.Callsign, x.Colour, x.OnlinePilotId);
}

/// <summary>A pilot's timing in a <see cref="LinkedSessionSnapshot"/>.</summary>
public sealed class LinkedPilotTimingSnapshot
{
    public Dictionary<Guid, Detection> Detections { get; } = new();
    public Dictionary<(Guid Start, Guid End), LinkedLap> Laps { get; } = new();
    public List<TimingMoment> Moments { get; } = new();
    public Guid? LastLapGateDetectionId { get; set; }
}
