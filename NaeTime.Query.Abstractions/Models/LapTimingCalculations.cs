namespace NaeTime.Query.Abstractions.Models;

/// <summary>
/// How a pilot's laps are grouped into runs and their consecutive lap records worked out. Shared so that everything showing timing
/// (the client's server and browser, and NaeTime Online) works them out the same way.
/// </summary>
public static class LapTimingCalculations
{
    public static IEnumerable<IEnumerable<OpenPracticeLap>> GetConsecutiveLapGroups(IEnumerable<OpenPracticeLap> laps)
    {
        List<OpenPracticeLap> orderedLaps = laps.OrderBy(l => l.StartDetection.UtcTime).ToList();

        List<List<OpenPracticeLap>> lapGroups = new();

        List<OpenPracticeLap> currentGroup = new();

        for (int i = 0; i < orderedLaps.Count; i++)
        {
            // Always add the first lap to start a new group
            if (i == 0)
            {
                currentGroup.Add(orderedLaps[i]);
                continue;
            }

            OpenPracticeLap previousLap = orderedLaps[i - 1];
            OpenPracticeLap currentLap = orderedLaps[i];

            if (previousLap.EndDetection.Id != currentLap.StartDetection.Id)
            {
                // Not consecutive, start a new group
                lapGroups.Add(currentGroup);
                currentGroup = new List<OpenPracticeLap> { currentLap };
            }
            else
            {
                // Consecutive, add to the current group
                currentGroup.Add(currentLap);
            }
        }

        if (currentGroup.Any())
        {
            lapGroups.Add(currentGroup);
        }

        return lapGroups;
    }
    private static Dictionary<uint, OpenPracticeLapRecord> GetGroupRecords(Guid sessionId, Guid trackId, Guid pilotId, List<OpenPracticeLap> lapGroup)
    {
        Dictionary<uint, OpenPracticeLapRecord> records = new();
        for (uint groupSize = 1; groupSize <= lapGroup.Count; groupSize++)
        {
            TimeSpan? bestDuration = null;
            List<OpenPracticeLap> bestLaps = new();

            // Slide a window of size groupSize over the validLaps
            for (int start = 0; start <= lapGroup.Count - groupSize; start++)
            {
                IEnumerable<OpenPracticeLap> group = lapGroup.Skip(start).Take((int)groupSize);
                TimeSpan totalDuration = group.Aggregate(TimeSpan.Zero, (sum, lap) => sum + lap.Duration);

                if (bestDuration == null || totalDuration < bestDuration)
                {
                    bestDuration = totalDuration;
                    bestLaps.Clear();
                    bestLaps.AddRange(group);
                }
            }

            if (bestDuration != null)
            {
                records[groupSize] = new OpenPracticeLapRecord(sessionId, trackId, pilotId, groupSize, bestLaps, bestDuration.Value);
            }
        }

        return records;
    }
    public static Dictionary<uint, OpenPracticeLapRecord> GetPilotRecords(Guid sessionId, Guid trackId, Guid pilotId, IEnumerable<IEnumerable<OpenPracticeLap>> lapGroups)
    {
        Dictionary<uint, OpenPracticeLapRecord> pilotRecords = new();
        foreach (List<OpenPracticeLap> lapGroup in lapGroups.Select(x => x.ToList()))
        {
            Dictionary<uint, OpenPracticeLapRecord> groupRecords = GetGroupRecords(sessionId, trackId, pilotId, lapGroup);
            foreach (var record in groupRecords)
            {
                if (!pilotRecords.ContainsKey(record.Key) || record.Value.Record < pilotRecords[record.Key].Record)
                {
                    pilotRecords[record.Key] = record.Value;
                }
            }
        }
        return pilotRecords;
    }
    public static Dictionary<uint, IEnumerable<OpenPracticeLapRecord>> GetSessionRecords(IReadOnlyDictionary<Guid, IDictionary<uint, OpenPracticeLapRecord>> pilotRecords)
    {
        Dictionary<uint, List<OpenPracticeLapRecord>> sessionRecords = new();
        foreach (var pilotEntry in pilotRecords)
        {
            foreach (var recordEntry in pilotEntry.Value)
            {
                uint lapCount = recordEntry.Key;
                OpenPracticeLapRecord record = recordEntry.Value;
                if (!sessionRecords.ContainsKey(lapCount))
                {
                    sessionRecords[lapCount] = new List<OpenPracticeLapRecord>();
                }
                sessionRecords[lapCount].Add(record);
            }
        }
        foreach (var lapCount in sessionRecords.Keys.ToList())
        {
            sessionRecords[lapCount].Sort((x, y) => x.Record.CompareTo(y.Record));
        }
        return sessionRecords.ToDictionary(kvp => kvp.Key, kvp => (IEnumerable<OpenPracticeLapRecord>)kvp.Value);
    }

    /// <summary>Puts a session's timing together from its pilots' timing. Only pilots with detections in the session are included.</summary>
    public static SessionTimingInformation CombinePilotTiming(IEnumerable<KeyValuePair<Guid, SessionPilotTimingInfo>> pilotTiming)
    {
        Dictionary<Guid, IEnumerable<TimingMoment>> moments = new();
        Dictionary<Guid, IDictionary<Guid, Detection>> detections = new();
        Dictionary<Guid, IEnumerable<IEnumerable<OpenPracticeLap>>> lapGroups = new();
        Dictionary<Guid, IDictionary<uint, OpenPracticeLapRecord>> lapRecords = new();
        Dictionary<Guid, Guid> lastLapGateDetections = new();

        foreach ((Guid pilotId, SessionPilotTimingInfo pilot) in pilotTiming.Where(x => x.Value.IndexedDetections.Count > 0))
        {
            moments[pilotId] = pilot.Moments;
            detections[pilotId] = pilot.IndexedDetections;
            lapGroups[pilotId] = pilot.LapGroups;
            lapRecords[pilotId] = pilot.LapRecords;
            if (pilot.LastLapGateDetectionId.HasValue)
            {
                lastLapGateDetections[pilotId] = pilot.LastLapGateDetectionId.Value;
            }
        }

        return new SessionTimingInformation(moments, detections, lapGroups, lapRecords, GetSessionRecords(lapRecords), lastLapGateDetections);
    }
}
