using NaeTime.Query.Abstractions.Models;
using SessionType = NaeTime.Events.Integration.Models.SessionType;

namespace NaeTime.Events.Integration;

/// <summary>
/// Works out the integration events that take a pilot's timing in a session from how it was to how it is now: the detections, laps and
/// timing moments that were recorded, changed or removed. Applying them in order to the earlier timing gives the timing now.
/// </summary>
public static class PilotTimingChanges
{
    /// <param name="before">The pilot's timing before the change; null when they had none, so everything they have now is recorded.</param>
    public static IReadOnlyList<object> Between(Guid sessionId, SessionType sessionType, Guid trackId, Guid pilotId, SessionPilotTimingInfo? before, SessionPilotTimingInfo after)
    {
        List<object> changes = [];

        Dictionary<Guid, Detection> previousDetections = before != null ? GetDetections(before) : [];
        Dictionary<Guid, Detection> detections = GetDetections(after);
        Dictionary<(Guid, Guid), TimedLap> previousLaps = before != null ? GetLaps(before) : [];
        Dictionary<(Guid, Guid), TimedLap> laps = GetLaps(after);

        // Detections first and their removal last, so a lap never refers to a detection that isn't there.
        foreach (Detection detection in detections.Values.OrderBy(x => x.UtcTime).ThenBy(x => x.Id))
        {
            if (!previousDetections.TryGetValue(detection.Id, out Detection? previous))
            {
                changes.Add(new PilotDetectionRecorded(sessionId, sessionType, trackId, pilotId, detection));
            }
            else if (previous != detection)
            {
                changes.Add(new PilotDetectionChanged(sessionId, sessionType, trackId, pilotId, detection));
            }
        }

        foreach ((Guid start, Guid end) in previousLaps.Keys.Where(x => !laps.ContainsKey(x)))
        {
            changes.Add(new PilotLapRemoved(sessionId, sessionType, trackId, pilotId, start, end));
        }
        foreach (((Guid, Guid) key, TimedLap lap) in laps)
        {
            if (!previousLaps.TryGetValue(key, out TimedLap? previous))
            {
                changes.Add(new PilotLapRecorded(sessionId, sessionType, trackId, pilotId, lap));
            }
            else if (!IsSame(previous, lap))
            {
                changes.Add(new PilotLapChanged(sessionId, sessionType, trackId, pilotId, lap));
            }
        }

        foreach (Guid detectionId in previousDetections.Keys.Where(x => !detections.ContainsKey(x)))
        {
            changes.Add(new PilotDetectionRemoved(sessionId, sessionType, trackId, pilotId, detectionId));
        }

        // Moments are in time order, so usually only the end of the list has changed.
        List<TimingMoment> previousMoments = before?.Moments.ToList() ?? [];
        List<TimingMoment> moments = after.Moments.ToList();
        int from = 0;
        while (from < previousMoments.Count && from < moments.Count && previousMoments[from] == moments[from])
        {
            from++;
        }
        if (from < previousMoments.Count || from < moments.Count)
        {
            changes.Add(new PilotTimingMomentsChanged(sessionId, sessionType, trackId, pilotId, from, moments.Skip(from).ToList()));
        }

        return changes;
    }

    /// <summary>The pilot's detections, with every detection their laps start and end on, as laps are sent by their detections.</summary>
    private static Dictionary<Guid, Detection> GetDetections(SessionPilotTimingInfo timing)
    {
        Dictionary<Guid, Detection> detections = new(timing.IndexedDetections);
        foreach (OpenPracticeLap lap in timing.LapGroups.SelectMany(x => x))
        {
            detections.TryAdd(lap.StartDetection.Id, lap.StartDetection);
            detections.TryAdd(lap.EndDetection.Id, lap.EndDetection);
        }
        return detections;
    }

    private static Dictionary<(Guid, Guid), TimedLap> GetLaps(SessionPilotTimingInfo timing)
    {
        Dictionary<(Guid, Guid), TimedLap> laps = [];
        foreach (OpenPracticeLap lap in timing.LapGroups.SelectMany(x => x))
        {
            laps.TryAdd((lap.StartDetection.Id, lap.EndDetection.Id), new TimedLap(lap.StartDetection.Id, lap.EndDetection.Id, lap.Duration, lap.Splits));
        }
        return laps;
    }

    public static bool IsSame(TimedLap previous, TimedLap lap)
        => previous.Duration == lap.Duration && (previous.Splits ?? []).SequenceEqual(lap.Splits ?? []);
}
