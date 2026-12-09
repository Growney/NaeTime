using NaeTime.Events.Domain;
using NaeTime.Query.Abstractions.Models;
using NaeTime.Query.Abstractions.Projections;
using System.Collections.Concurrent;

namespace NaeTime.Query.Projections;

public class TimingProjection : ITimingProjection
{
    private readonly ConcurrentDictionary<Guid, Guid> _sessionTracks = new();
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, byte>> _trackDetectors = new();
    private readonly ConcurrentDictionary<Guid, OpenPracticePilotPackEnd> _packEnds = new();
    private readonly ConcurrentDictionary<Guid, Detection> _detections = new();
    private Guid? _activeSession;
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<byte, Guid>> _pilotLanes = new();
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<byte, bool>> _laneStatus = new();
    private readonly ConcurrentDictionary<Guid, TimeSpan> _minimumLapTimes = new();
    private readonly ConcurrentDictionary<Guid, TimeSpan> _maximumLapTimes = new();
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, TimeSpan>> _sessionPilotMinimumLapTimes = new();
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, TimeSpan>> _sessionPilotMaximumLap = new();
    private readonly ConcurrentDictionary<Guid, RaceState> _races = new();
    // sessionId -> the race most recently set up in it
    private readonly ConcurrentDictionary<Guid, Guid> _latestSessionRaces = new();

    // Immutable so the snapshot can share instances with the live projection.
    private record RaceState(Guid RaceId, Guid SessionId, IReadOnlyList<OpenPracticeRaceLaneConfiguration> Lanes, uint LapCount, TimeSpan Countdown = default, long StartSoftwareTime = 0, DateTime? StartUtcTime = null, DateTime? FinishedUtcTime = null, DateTime? CancelledUtcTime = null)
    {
        /// <summary>
        /// True once the race's start time has passed, unless it was called off before then.
        /// </summary>
        public bool HasStarted(DateTime utcNow) => StartUtcTime.HasValue
            && StartUtcTime.Value <= utcNow
            && !(CancelledUtcTime < StartUtcTime)
            && !(FinishedUtcTime < StartUtcTime);

        public DateTime? EndUtcTime => FinishedUtcTime ?? CancelledUtcTime;
    }

    private class TimingProjectionSnapshot
    {
        public Dictionary<Guid, Guid> SessionTracks { get; set; } = new();
        public Dictionary<Guid, Dictionary<Guid, byte>> TrackDetectors { get; set; } = new();
        public Dictionary<Guid, OpenPracticePilotPackEnd> PackEnds { get; set; } = new();
        public Dictionary<Guid, Detection> Detections { get; set; } = new();
        public Guid? ActiveSession { get; set; }
        public Dictionary<Guid, Dictionary<byte, Guid>> PilotLanes { get; set; } = new();
        public Dictionary<Guid, Dictionary<byte, bool>> LaneStatus { get; set; } = new();
        public Dictionary<Guid, TimeSpan> MinimumLapTimes { get; set; } = new();
        public Dictionary<Guid, TimeSpan> MaximumLapTimes { get; set; } = new();
        public Dictionary<Guid, Dictionary<Guid, TimeSpan>> SessionPilotMinimumLapTimes { get; set; } = new();
        public Dictionary<Guid, Dictionary<Guid, TimeSpan>> SessionPilotMaximumLapTimes { get; set; } = new();
        public Dictionary<Guid, RaceState> Races { get; set; } = new();
        public Dictionary<Guid, Guid> LatestSessionRaces { get; set; } = new();
    }

    // The snapshot is a copy so the projection can keep changing after it's taken. Restore copies again because
    // the in-memory snapshot repository hands the same snapshot object to every projection restored from it.
    private TimingProjectionSnapshot Snapshot() => new()
    {
        SessionTracks = new(_sessionTracks),
        TrackDetectors = CopyNested(_trackDetectors),
        PackEnds = new(_packEnds),
        Detections = new(_detections),
        ActiveSession = _activeSession,
        PilotLanes = CopyNested(_pilotLanes),
        LaneStatus = CopyNested(_laneStatus),
        MinimumLapTimes = new(_minimumLapTimes),
        MaximumLapTimes = new(_maximumLapTimes),
        SessionPilotMinimumLapTimes = CopyNested(_sessionPilotMinimumLapTimes),
        SessionPilotMaximumLapTimes = CopyNested(_sessionPilotMaximumLap),
        Races = new(_races),
        LatestSessionRaces = new(_latestSessionRaces),
    };

    private void Restore(TimingProjectionSnapshot snapshot)
    {
        RestoreInto(_sessionTracks, snapshot.SessionTracks);
        RestoreNestedInto(_trackDetectors, snapshot.TrackDetectors);
        RestoreInto(_packEnds, snapshot.PackEnds);
        RestoreInto(_detections, snapshot.Detections);
        _activeSession = snapshot.ActiveSession;
        RestoreNestedInto(_pilotLanes, snapshot.PilotLanes);
        RestoreNestedInto(_laneStatus, snapshot.LaneStatus);
        RestoreInto(_minimumLapTimes, snapshot.MinimumLapTimes);
        RestoreInto(_maximumLapTimes, snapshot.MaximumLapTimes);
        RestoreNestedInto(_sessionPilotMinimumLapTimes, snapshot.SessionPilotMinimumLapTimes);
        RestoreNestedInto(_sessionPilotMaximumLap, snapshot.SessionPilotMaximumLapTimes);
        RestoreInto(_races, snapshot.Races);
        RestoreInto(_latestSessionRaces, snapshot.LatestSessionRaces);
    }

    private static Dictionary<TKey, Dictionary<TInnerKey, TValue>> CopyNested<TKey, TInnerKey, TValue>(ConcurrentDictionary<TKey, ConcurrentDictionary<TInnerKey, TValue>> source)
        where TKey : notnull
        where TInnerKey : notnull
        => source.ToDictionary(x => x.Key, x => new Dictionary<TInnerKey, TValue>(x.Value));

    private static void RestoreInto<TKey, TValue>(ConcurrentDictionary<TKey, TValue> target, Dictionary<TKey, TValue> source)
        where TKey : notnull
    {
        target.Clear();
        foreach (var (key, value) in source)
        {
            target[key] = value;
        }
    }

    private static void RestoreNestedInto<TKey, TInnerKey, TValue>(ConcurrentDictionary<TKey, ConcurrentDictionary<TInnerKey, TValue>> target, Dictionary<TKey, Dictionary<TInnerKey, TValue>> source)
        where TKey : notnull
        where TInnerKey : notnull
    {
        target.Clear();
        foreach (var (key, value) in source)
        {
            target[key] = new ConcurrentDictionary<TInnerKey, TValue>(value);
        }
    }

    private void When(TrackDesigned designed)
    {
        ConcurrentDictionary<Guid, byte> detectors = new();

        _trackDetectors[designed.TrackId] = detectors;

        for (byte i = 0; i < designed.DetectorIds.Length; i++)
        {
            detectors[designed.DetectorIds[i]] = i;
        }
    }
    private void When(TrackDetectorAdded added)
    {
        if (!_trackDetectors.TryGetValue(added.TrackId, out var detectors))
        {
            return;
        }

        detectors[added.DetectorId] = added.OrdinalPosition;
    }
    private void When(TrackDetectorMoved moved)
    {
        if (!_trackDetectors.TryGetValue(moved.TrackId, out var detectors))
        {
            return;
        }

        detectors[moved.DetectorId] = moved.OrdinalPosition;
    }
    private void When(TrackDetectorRemoved removed)
    {
        if (!_trackDetectors.TryGetValue(removed.TrackId, out var detectors))
        {
            return;
        }

        detectors.Remove(removed.DetectorId, out var _);
    }
    private void When(OpenPracticePilotPackEndAdded added)
    {
        _packEnds[added.PackEndId] = new OpenPracticePilotPackEnd(added.PackEndId, added.SessionId, added.PilotId, added.SoftwareTime, added.UtcTime);
    }
    private void When(OpenPracticePilotPackEndRemoved removed)
    {
        _packEnds.Remove(removed.PackEndId, out var _);
    }
    private void When(OpenPracticeSessionScheduled scheduled)
    {
        if (scheduled.MinimumLapTime.HasValue)
        {
            _minimumLapTimes[scheduled.SessionId] = scheduled.MinimumLapTime.Value;
        }
        if (scheduled.MaximumLapTime.HasValue)
        {
            _maximumLapTimes[scheduled.SessionId] = scheduled.MaximumLapTime.Value;
        }

        _sessionTracks[scheduled.SessionId] = scheduled.TrackId;
    }
    private void When(OpenPracticeSessionTrackChanged changed)
    {
        _sessionTracks[changed.SessionId] = changed.NewTrackId;
    }
    private void When(OpenPracticeSessionMinimumLapTimeSet set)
    {
        _minimumLapTimes[set.SessionId] = set.MinimumLapTime;
    }
    private void When(OpenPracticeSessionMaximumLapTimeSet set)
    {
        _maximumLapTimes[set.SessionId] = set.MaximumLapTime;
    }
    private void When(OpenPracticeSessionMinimumLapTimeReset reset)
    {
        _minimumLapTimes.TryRemove(reset.SessionId, out _);
    }
    private void When(OpenPracticeSessionMaximumLapTimeReset reset)
    {
        _maximumLapTimes.TryRemove(reset.SessionId, out _);
    }
    private void When(OpenPracticeSessionPilotMinimumLapTimeReset pilotMinimumLapTimeReset)
    {
        ConcurrentDictionary<Guid, TimeSpan> pilotMinimumLapTimes = _sessionPilotMinimumLapTimes.GetOrAdd(pilotMinimumLapTimeReset.SessionId, _ => new());
        pilotMinimumLapTimes.TryRemove(pilotMinimumLapTimeReset.PilotId, out _);
    }
    private void When(OpenPracticeSessionPilotMinimumLapTimeSet pilotMinimumLapTimeSet)
    {
        ConcurrentDictionary<Guid, TimeSpan> pilotMinimumLapTimes = _sessionPilotMinimumLapTimes.GetOrAdd(pilotMinimumLapTimeSet.SessionId, _ => new());
        pilotMinimumLapTimes[pilotMinimumLapTimeSet.PilotId] = pilotMinimumLapTimeSet.MinimumLapTime;
    }
    private void When(OpenPracticeSessionPilotMaximumLapTimeReset pilotMaximumLapTimeReset)
    {
        ConcurrentDictionary<Guid, TimeSpan> pilotMaximumLapTimes = _sessionPilotMaximumLap.GetOrAdd(pilotMaximumLapTimeReset.SessionId, _ => new());
        pilotMaximumLapTimes.TryRemove(pilotMaximumLapTimeReset.PilotId, out _);
    }
    private void When(OpenPracticeSessionPilotMaximumLapTimeSet pilotMaximumLapTimeSet)
    {
        ConcurrentDictionary<Guid, TimeSpan> pilotMaximumLapTimes = _sessionPilotMaximumLap.GetOrAdd(pilotMaximumLapTimeSet.SessionId, _ => new());
        pilotMaximumLapTimes[pilotMaximumLapTimeSet.PilotId] = pilotMaximumLapTimeSet.MaximumLapTime;
    }
    private (Guid? sessionID, Guid? pilotId, bool? isLaneEnabled, Guid? trackId) GetActiveDetails(byte lane)
    {
        if (_activeSession == null)
        {
            return (null, null, null, null);
        }
        Guid? trackId = null;
        if (_sessionTracks.TryGetValue(_activeSession.Value, out var storedTrackId))
        {
            trackId = storedTrackId;
        }

        if (!_laneStatus.TryGetValue(_activeSession.Value, out var statuses))
        {
            return (_activeSession, null, null, trackId);
        }

        statuses.TryGetValue(lane, out var isEnabled);

        if (!_pilotLanes.TryGetValue(_activeSession.Value, out var pilots) || !pilots.TryGetValue(lane, out var pilotId))
        {
            return (_activeSession, null, isEnabled, trackId);
        }

        return (_activeSession, pilotId, isEnabled, trackId);
    }
    private void When(HardwareDetectionOccured occured)
    {
        (Guid? sessionId, Guid? pilotId, bool? isLaneEnabled, Guid? trackId) = GetActiveDetails(occured.Lane);

        _detections[occured.Id] = new Detection(occured.Id, sessionId, trackId, pilotId, occured.TimerId, isLaneEnabled ?? true, occured.Lane, occured.HardwareTime, occured.SoftwareTime, occured.UtcTime);
    }
    private void When(DetectionManuallyTriggered triggered)
    {
        (Guid? sessionId, Guid? pilotId, bool? isLaneEnabled, Guid? trackId) = GetActiveDetails(triggered.Lane);

        _detections[triggered.Id] = new Detection(triggered.Id, sessionId, trackId, pilotId, triggered.TimerId, isLaneEnabled ?? true, triggered.Lane, triggered.HardwareTime, triggered.SoftwareTime, triggered.UtcTime);
    }
    private void When(DetectionSessionOverridden overridden)
    {
        if (!_detections.TryGetValue(overridden.Id, out var detection))
        {
            return;
        }

        Guid? trackId = detection.TrackId;
        if (_sessionTracks.TryGetValue(overridden.SessionId, out var sessionTrackId))
        {
            trackId = sessionTrackId;
        }

        _detections[overridden.Id] = detection with
        {
            SessionId = overridden.SessionId,
            TrackId = trackId,
        };
    }
    private void When(DetectionPilotOverridden overridden)
    {
        if (!_detections.TryGetValue(overridden.Id, out var detection))
        {
            return;
        }

        _detections[overridden.Id] = detection with { PilotId = overridden.PilotId };
    }
    private void When(DetectionStatusSet statusSet)
    {
        if (!_detections.TryGetValue(statusSet.Id, out var detection))
        {
            return;
        }

        _detections[statusSet.Id] = detection with { IsValid = statusSet.IsValid, IsStatusSet = true };
    }
    private void When(DetectionMoved moved)
    {
        if (!_detections.TryGetValue(moved.Id, out var detection))
        {
            return;
        }

        _detections[moved.Id] = detection with
        {
            SoftwareTime = moved.SoftwareTime,
            UtcTime = moved.UtcTime,
        };
    }
    private void When(OpenPracticeSessionActivated activated)
    {
        _activeSession = activated.SessionId;
    }
    private void When(OpenPracticeSessionDeactivated _)
    {
        _activeSession = null;
    }
    private void When(OpenPracticeSessionLanePilotSet set)
    {
        _pilotLanes.GetOrAdd(set.SessionId, _ => new())[set.Lane] = set.PilotId;
    }
    private void When(OpenPracticeSessionLanePilotReset reset)
    {
        if (_pilotLanes.TryGetValue(reset.SessionId, out var pilots))
        {
            pilots.TryRemove(reset.Lane, out _);
        }
    }
    private void When(OpenPracticeSessionLanePilotSwapped swapped)
    {
        var pilots = _pilotLanes.GetOrAdd(swapped.SessionId, _ => new());
        if (swapped.PilotId.HasValue)
        {
            pilots[swapped.Lane] = swapped.PilotId.Value;
        }
        else
        {
            pilots.TryRemove(swapped.Lane, out _);
        }
    }
    private void When(OpenPracticeSessionLaneConfigured configured)
    {
        _laneStatus.GetOrAdd(configured.SessionId, _ => new())[configured.Lane] = true;
    }
    private void When(OpenPracticeSessionLaneStatusSet statusSet)
    {
        _laneStatus.GetOrAdd(statusSet.SessionId, _ => new())[statusSet.Lane] = statusSet.IsEnabled;
    }
    private void When(OpenPracticeRaceConfigured configured)
    {
        _races[configured.RaceId] = new RaceState(configured.RaceId, configured.SessionId, configured.Lanes, configured.LapCount);
        _latestSessionRaces[configured.SessionId] = configured.RaceId;
    }
    private void When(OpenPracticeRaceCountdownStarted started)
    {
        if (_races.TryGetValue(started.RaceId, out RaceState? race))
        {
            _races[started.RaceId] = race with { Countdown = started.Countdown, StartSoftwareTime = started.StartSoftwareTime, StartUtcTime = started.StartUtcTime };
        }
    }
    private void When(OpenPracticeRaceFinished finished)
    {
        if (_races.TryGetValue(finished.RaceId, out RaceState? race))
        {
            _races[finished.RaceId] = race with { FinishedUtcTime = finished.UtcTime };
        }
    }
    private void When(OpenPracticeRaceCancelled cancelled)
    {
        if (_races.TryGetValue(cancelled.RaceId, out RaceState? race))
        {
            _races[cancelled.RaceId] = race with { CancelledUtcTime = cancelled.UtcTime };
        }
    }
    private Dictionary<Guid, Dictionary<Guid, Detection>> GetSessionDetections(Guid sessionId, Guid trackId)
    {
        var selectedDetections = _detections.Values.Where(x => x.SessionId == sessionId && x.TrackId == trackId);

        Dictionary<Guid, Dictionary<Guid, Detection>> results = new();

        foreach(var detection in selectedDetections)
        {
            if (!detection.PilotId.HasValue)
            {
                continue;
            }

            if(!results.TryGetValue(detection.PilotId.Value,out var detections))
            {
                detections = new();
                results.Add(detection.PilotId.Value, detections);
            }

            detections[detection.Id] = detection;
        }

        return results;
    }
    private IEnumerable<Detection> GetPilotDetections(Guid sessionId, Guid trackId, Guid pilotId)
        => _detections.Values.Where(x => x.SessionId == sessionId && x.TrackId == trackId && x.PilotId == pilotId);
    private TimeSpan GetMinimumLapTime(Guid sessionId, Guid pilotId)
    {
        ConcurrentDictionary<Guid, TimeSpan> pilotMinimumLapTimes = _sessionPilotMinimumLapTimes.GetOrAdd(sessionId, _ => new());
        if (pilotMinimumLapTimes.TryGetValue(pilotId, out TimeSpan pilotMinLapTime))
        {
            return pilotMinLapTime;
        }
        if (_minimumLapTimes.TryGetValue(sessionId, out TimeSpan sessionMinLapTime))
        {
            return sessionMinLapTime;
        }
        return TimeSpan.Zero;
    }
    private TimeSpan GetMaximumLapTime(Guid sessionId, Guid pilotId)
    {
        ConcurrentDictionary<Guid, TimeSpan> pilotMaximumLapTimes = _sessionPilotMaximumLap.GetOrAdd(sessionId, _ => new());
        if (pilotMaximumLapTimes.TryGetValue(pilotId, out TimeSpan pilotMaxLapTime))
        {
            return pilotMaxLapTime;
        }
        if (_maximumLapTimes.TryGetValue(sessionId, out TimeSpan sessionMaxLapTime))
        {
            return sessionMaxLapTime;
        }
        return TimeSpan.FromMinutes(1); // Default maximum lap time
    }

    private static TimeSpan CalculateDuration(Guid? startTimerId, ulong? startHardwareTime, long? startSoftwareTime, DateTime startUtcTime, Guid? endTimerId, ulong? endHardwareTime, long? endSoftwareTime, DateTime endUtcTime)
    {
        if (startTimerId.HasValue && endTimerId.HasValue && startTimerId == endTimerId && startHardwareTime.HasValue && endHardwareTime.HasValue)
        {
            if (endHardwareTime.Value >= startHardwareTime.Value)
            {
                return TimeSpan.FromMicroseconds(endHardwareTime.Value - startHardwareTime.Value);
            }
        }
        if (startSoftwareTime.HasValue && endSoftwareTime.HasValue && endSoftwareTime >= startSoftwareTime)
        {
            return TimeSpan.FromMilliseconds(endSoftwareTime.Value - startSoftwareTime.Value);
        }
        if (endUtcTime >= startUtcTime)
        {
            return endUtcTime - startUtcTime;
        }
        return CalculateDuration(endTimerId, endHardwareTime, endSoftwareTime, endUtcTime, startTimerId, startHardwareTime, startSoftwareTime, startUtcTime);
    }
    private static TimeSpan CalculateDuration(Detection start, Detection end)
        => CalculateDuration(start.TimerId, start.HardwareTime, start.SoftwareTime, start.UtcTime, end.TimerId, end.HardwareTime, end.SoftwareTime, end.UtcTime);

    /// <summary>
    /// Gets the position of the detection's timer on its track (0 is the lap gate) and the highest position on that track.
    /// </summary>
    private bool TryGetTrackOrdinal(Detection detection, out byte trackOrdinal, out byte lastOrdinal)
    {
        trackOrdinal = 0;
        lastOrdinal = 0;

        if (!detection.TrackId.HasValue || !_trackDetectors.TryGetValue(detection.TrackId.Value, out var trackOrdinals))
        {
            return false;
        }

        if (!detection.TimerId.HasValue || !trackOrdinals.TryGetValue(detection.TimerId.Value, out trackOrdinal))
        {
            return false;
        }

        lastOrdinal = trackOrdinals.Values.DefaultIfEmpty((byte)0).Max();
        return true;
    }
    /// <summary>
    /// True when the detection was made by the track's lap gate (or the track's layout is unknown).
    /// </summary>
    private bool IsLapGateDetection(Detection detection)
        => !TryGetTrackOrdinal(detection, out byte trackOrdinal, out _) || trackOrdinal == 0;

    private IEnumerable<TimingMoment> GetTimingMoments(Guid sessionId, Guid trackId, Guid pilotId, IEnumerable<Detection> pilotDetections)
    {
        if (!pilotDetections.Any())
        {
            return Enumerable.Empty<TimingMoment>();
        }

        IEnumerable<OpenPracticePilotPackEnd> packEnds = _packEnds.Values.Where(x => x.PilotId == pilotId && x.SessionId == sessionId);
        IEnumerable<OpenPracticeRaceStart> raceStarts = GetPilotRaceStarts(sessionId, pilotId);

        TimeSpan minimumLapTime = GetMinimumLapTime(sessionId, pilotId);
        TimeSpan maximumLapTime = GetMaximumLapTime(sessionId, pilotId);
        // Only worked out if a lap runs over the maximum, as it means building the pilot's races.
        HashSet<Guid>? raceCountedPasses = null;

        IEnumerable<ITimingOccasion> orderedOccasions = pilotDetections.AsEnumerable<ITimingOccasion>().Union(packEnds).Union(raceStarts).OrderBy(d => d.UtcTime);

        List<TimingMoment> moments = new();

        Detection? lapStartedDetection = null;
        // The detection the current split is being timed from and the track ordinal it was made at.
        // Only tracked while a lap is in progress; the lap gate is ordinal 0.
        Detection? splitStartDetection = null;
        byte? splitStartOrdinal = null;

        foreach (ITimingOccasion occasion in orderedOccasions)
        {
            switch (occasion)
            {
                case OpenPracticePilotPackEnd packEnd:
                    {
                        if (lapStartedDetection != null)
                        {
                            moments.Add(new TimingMoment(sessionId, trackId, pilotId, packEnd.Id, TimingMoment.TimingMomentType.LapStoppedByEndOfPack));
                        }
                        else
                        {
                            moments.Add(new TimingMoment(sessionId, trackId, pilotId, packEnd.Id, TimingMoment.TimingMomentType.EndOfPack));
                        }
                        // Reset lap and split tracking
                        lapStartedDetection = null;
                        splitStartDetection = null;
                        splitStartOrdinal = null;
                    }
                    break;
                case OpenPracticeRaceStart raceStart:
                    {
                        // Pilots line up for a race so whatever lap they were on is over; their whole shot starts the next one.
                        moments.Add(new TimingMoment(sessionId, trackId, pilotId, raceStart.RaceId, lapStartedDetection != null ? TimingMoment.TimingMomentType.LapStoppedByRaceStart : TimingMoment.TimingMomentType.RaceStarted));
                        lapStartedDetection = null;
                        splitStartDetection = null;
                        splitStartOrdinal = null;
                    }
                    break;
                case Detection detection:
                    {
                        if (!detection.IsValid)
                        {
                            moments.Add(new TimingMoment(sessionId, trackId, pilotId, detection.Id, TimingMoment.TimingMomentType.DetectionDiscardedAsItsInvalid));
                            continue;
                        }

                        if (!TryGetTrackOrdinal(detection, out byte trackOrdinal, out byte lastOrdinal))
                        {
                            continue;
                        }

                        if (trackOrdinal == 0)
                        {
                            if (lapStartedDetection == null)
                            {
                                // Lap start
                                lapStartedDetection = detection;
                                splitStartDetection = detection;
                                splitStartOrdinal = 0;
                                moments.Add(new TimingMoment(sessionId, trackId, pilotId, detection.Id, TimingMoment.TimingMomentType.LapStarted));
                                continue;
                            }

                            // Lap end
                            TimeSpan lapDuration = CalculateDuration(lapStartedDetection, detection);
                            if (lapDuration < minimumLapTime)
                            {
                                // The lap, and the splits within it, carry on as if this detection never happened.
                                moments.Add(new TimingMoment(sessionId, trackId, pilotId, detection.Id, TimingMoment.TimingMomentType.DetectionDiscardedDueToMinimiumLapTime));
                                continue;
                            }

                            // Over the maximum the pilot is taken to have crashed or landed, so the lap isn't counted (an automatic end of
                            // pack) unless the marshal has marked the detection valid, which includes it. A race pass is judged by its
                            // race, so it's included if the race counted it.
                            if (lapDuration > maximumLapTime
                                && !detection.IsStatusSet
                                && !(raceCountedPasses ??= GetRaceCountedPasses(sessionId, pilotId)).Contains(detection.Id))
                            {
                                moments.Add(new TimingMoment(sessionId, trackId, pilotId, detection.Id, TimingMoment.TimingMomentType.LapInvalidatedDueToMaximumLapTime));
                            }
                            else
                            {
                                // The final split runs from the last split detector back to the lap gate.
                                if (lastOrdinal > 0 && splitStartDetection != null && splitStartOrdinal == lastOrdinal)
                                {
                                    TimeSpan finalSplitDuration = CalculateDuration(splitStartDetection, detection);
                                    moments.Add(new TimingMoment(sessionId, trackId, pilotId, detection.Id, TimingMoment.TimingMomentType.SplitCompleted, finalSplitDuration, (byte)(lastOrdinal + 1)));
                                }
                                moments.Add(new TimingMoment(sessionId, trackId, pilotId, detection.Id, TimingMoment.TimingMomentType.LapCompleted, lapDuration));
                            }

                            // Start a new lap, and its first split, from this detection
                            lapStartedDetection = detection;
                            splitStartDetection = detection;
                            splitStartOrdinal = 0;
                        }
                        else
                        {
                            // Split detections never start or end a lap so the minimum/maximum lap time rules don't apply.
                            if (lapStartedDetection == null || splitStartDetection == null || !splitStartOrdinal.HasValue || trackOrdinal <= splitStartOrdinal.Value)
                            {
                                // No lap in progress, or a repeat/out of order detection at a split already passed this lap.
                                moments.Add(new TimingMoment(sessionId, trackId, pilotId, detection.Id, TimingMoment.TimingMomentType.SplitSkipped, null, trackOrdinal));
                                continue;
                            }

                            if (trackOrdinal == splitStartOrdinal.Value + 1)
                            {
                                TimeSpan splitDuration = CalculateDuration(splitStartDetection, detection);
                                moments.Add(new TimingMoment(sessionId, trackId, pilotId, detection.Id, TimingMoment.TimingMomentType.SplitCompleted, splitDuration, trackOrdinal));
                            }
                            else
                            {
                                // One or more split detectors were missed so the time can't be attributed to a single split.
                                moments.Add(new TimingMoment(sessionId, trackId, pilotId, detection.Id, TimingMoment.TimingMomentType.SplitSkipped, null, trackOrdinal));
                            }

                            // Time the next split from this detector.
                            splitStartDetection = detection;
                            splitStartOrdinal = trackOrdinal;
                        }
                    }
                    break;
                default:
                    break;
            }
        }

        if (lapStartedDetection != null)
        {
            TimeSpan lapDuration = CalculateDuration(
                        lapStartedDetection.TimerId, lapStartedDetection.HardwareTime, lapStartedDetection.SoftwareTime, lapStartedDetection.UtcTime,
                        null, null, null, DateTime.UtcNow);

            if (lapDuration > maximumLapTime)
            {
                moments.Add(new TimingMoment(sessionId, trackId, pilotId, null, TimingMoment.TimingMomentType.LapInvalidatedDueToMaximumLapTime));
            }
        }
        return moments;
    }
    private static IEnumerable<IEnumerable<OpenPracticeLap>> GetPilotSessionLapGroups(Guid sessionId, Guid trackId, Guid pilotId, IDictionary<Guid, Detection> pilotDetections, IEnumerable<TimingMoment> moments)
    {
        if (!pilotDetections.Any())
        {
            return Enumerable.Empty<IEnumerable<OpenPracticeLap>>();
        }

        List<OpenPracticeLap> laps = new();
        Detection? lapStartDetection = null;
        List<OpenPracticeSplit> lapSplits = new();
        foreach (TimingMoment moment in moments)
        {
            if (!moment.MomentId.HasValue)
            {
                continue;
            }

            switch (moment.Type)
            {
                case TimingMoment.TimingMomentType.LapStarted:
                case TimingMoment.TimingMomentType.LapInvalidatedDueToMaximumLapTime:
                    lapStartDetection = pilotDetections[moment.MomentId.Value];
                    lapSplits = new();
                    break;
                case TimingMoment.TimingMomentType.LapStoppedByEndOfPack:
                case TimingMoment.TimingMomentType.EndOfPack:
                case TimingMoment.TimingMomentType.LapStoppedByRaceStart:
                case TimingMoment.TimingMomentType.RaceStarted:
                    lapStartDetection = null;
                    lapSplits = new();
                    break;
                case TimingMoment.TimingMomentType.SplitCompleted when lapStartDetection != null && moment.Duration.HasValue && moment.SplitNumber.HasValue:
                    lapSplits.Add(new OpenPracticeSplit(moment.SplitNumber.Value, moment.MomentId.Value, moment.Duration.Value));
                    break;
                case TimingMoment.TimingMomentType.LapCompleted when lapStartDetection != null:
                    {
                        Detection lapEndDetection = pilotDetections[moment.MomentId.Value];
                        TimeSpan lapDuration = CalculateDuration(lapStartDetection, lapEndDetection);
                        laps.Add(new OpenPracticeLap(sessionId, trackId, pilotId, lapStartDetection, lapEndDetection, lapDuration, lapSplits));
                        lapStartDetection = lapEndDetection;
                        lapSplits = new();
                    }
                    break;
            }
        }
        return GetConsecutiveLapGroups(laps);
    }
    private static IEnumerable<IEnumerable<OpenPracticeLap>> GetConsecutiveLapGroups(IEnumerable<OpenPracticeLap> laps)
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
    private static Dictionary<uint, OpenPracticeLapRecord> GetPilotRecords(Guid sessionId, Guid trackId, Guid pilotId, IEnumerable<IEnumerable<OpenPracticeLap>> lapGroups)
    {
        Dictionary<uint, OpenPracticeLapRecord> pilotRecords = new();
        foreach (List<OpenPracticeLap> lapGroup in lapGroups)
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
    private static Dictionary<uint, IEnumerable<OpenPracticeLapRecord>> GetSessionRecords(Dictionary<Guid, IDictionary<uint, OpenPracticeLapRecord>> pilotRecords)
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

    public SessionTimingInformation GetSessionTimingInfo(Guid sessionId, Guid trackId)
    {
        Dictionary<Guid, Dictionary<Guid, Detection>> trackPilotsDetections = GetSessionDetections(sessionId, trackId);

        Dictionary<Guid, IEnumerable<TimingMoment>> allMoments = new();
        Dictionary<Guid, IDictionary<Guid, Detection>> allDetections = new();
        Dictionary<Guid, IEnumerable<IEnumerable<OpenPracticeLap>>> pilotLaps = new();
        Dictionary<Guid, IDictionary<uint, OpenPracticeLapRecord>> allRecords = new();
        Dictionary<Guid, Guid> lastLapGateDetections = new();

        foreach (KeyValuePair<Guid, Dictionary<Guid, Detection>> pilotEntry in trackPilotsDetections)
        {
            Guid pilotId = pilotEntry.Key;

            IDictionary<Guid, Detection> pilotDetections = pilotEntry.Value;
            allDetections[pilotId] = pilotDetections;
            if (GetLastLapGateDetection(pilotDetections.Values) is Detection lastLapGateDetection)
            {
                lastLapGateDetections[pilotId] = lastLapGateDetection.Id;
            }
            IEnumerable<TimingMoment> pilotMoments = GetTimingMoments(sessionId, trackId, pilotId, pilotDetections.Values);
            allMoments[pilotId] = pilotMoments;
            IEnumerable<IEnumerable<OpenPracticeLap>> pilotLapGroups = GetPilotSessionLapGroups(sessionId, trackId, pilotId, pilotDetections, pilotMoments);
            pilotLaps[pilotId] = pilotLapGroups;
            allRecords[pilotId] = GetPilotRecords(sessionId, trackId, pilotId, pilotLapGroups);
        }

        Dictionary<uint, IEnumerable<OpenPracticeLapRecord>> sessionRecords = GetSessionRecords(allRecords);

        return new SessionTimingInformation(allMoments, allDetections, pilotLaps, allRecords, sessionRecords, lastLapGateDetections);
    }
    public IEnumerable<Guid> GetSessionPilots(Guid sessionId, Guid trackId) => GetSessionDetections(sessionId, trackId).Keys.ToList();
    public SessionPilotTimingInfo GetSessionPilotTimingInfo(Guid sessionId, Guid trackId, Guid pilotId)
    {
        IEnumerable<Detection> detections = GetPilotDetections(sessionId, trackId, pilotId);
        IEnumerable<TimingMoment> moments = GetTimingMoments(sessionId, trackId, pilotId, detections);
        IDictionary<Guid, Detection> pilotDetections = detections.ToDictionary(x => x.Id);
        IEnumerable<IEnumerable<OpenPracticeLap>> pilotLaps = GetPilotSessionLapGroups(sessionId, trackId, pilotId, pilotDetections, moments);
        IDictionary<uint, OpenPracticeLapRecord> pilotRecords = GetPilotRecords(sessionId, trackId, pilotId, pilotLaps);

        return new SessionPilotTimingInfo(moments, pilotDetections, pilotLaps, pilotRecords, GetLastLapGateDetection(detections)?.Id);
    }
    /// <summary>
    /// The pilot's most recent lap gate detection. Split detections are excluded as they neither start nor end a lap,
    /// so they mustn't reset the lap timer (or its minimum/maximum lap time indication).
    /// </summary>
    public Detection? GetLastPilotDetection(Guid sessionId, Guid trackId, Guid pilotId) => GetLastLapGateDetection(GetPilotDetections(sessionId, trackId, pilotId));

    private Detection? GetLastLapGateDetection(IEnumerable<Detection> detections) => detections.Where(IsLapGateDetection).OrderByDescending(x => x.UtcTime).FirstOrDefault();
    public IEnumerable<TimingMoment> GetPilotMoments(Guid sessionId, Guid trackId, Guid pilotId)
    {
        IEnumerable<Detection> detections = GetPilotDetections(sessionId, trackId, pilotId);
        return GetTimingMoments(sessionId, trackId, pilotId, detections);
    }

    public Detection? GetDetection(Guid detectionId)
    {
        if (_detections.TryGetValue(detectionId, out var detection))
        {
            return detection;
        }
        return null;
    }

    /// <summary>
    /// The starts of the session's races the pilot is in that have already happened.
    /// </summary>
    private IEnumerable<OpenPracticeRaceStart> GetPilotRaceStarts(Guid sessionId, Guid pilotId)
    {
        DateTime utcNow = DateTime.UtcNow;
        return _races.Values
            .Where(race => race.SessionId == sessionId && race.HasStarted(utcNow) && race.Lanes.Any(lane => lane.PilotId == pilotId))
            .Select(race => new OpenPracticeRaceStart(race.RaceId, race.SessionId, race.StartSoftwareTime, race.StartUtcTime!.Value))
            .ToList();
    }

    /// <summary>
    /// The pilot's passes that count in the session's races (whole shots and laps), so practice timing can follow the race's judgement.
    /// </summary>
    private HashSet<Guid> GetRaceCountedPasses(Guid sessionId, Guid pilotId) => _races.Values
        .Where(race => race.SessionId == sessionId && !race.CancelledUtcTime.HasValue && race.Lanes.Any(lane => lane.PilotId == pilotId))
        .Select(BuildRace)
        .SelectMany(race => race?.Pilots.Where(pilot => pilot.PilotId == pilotId) ?? [])
        .SelectMany(pilot => pilot.Passes.Where(pass => pass.Type is OpenPracticeRacePassType.Holeshot or OpenPracticeRacePassType.Lap or OpenPracticeRacePassType.ExtraLap))
        .Select(pass => pass.Detection.Id)
        .ToHashSet();

    public OpenPracticeRace? GetRace(Guid raceId) => _races.TryGetValue(raceId, out RaceState? race) ? BuildRace(race) : null;

    public OpenPracticeRace? GetLatestRace(Guid sessionId) => _latestSessionRaces.TryGetValue(sessionId, out Guid raceId) ? GetRace(raceId) : null;

    public IReadOnlyList<OpenPracticeRace> GetSessionRaces(Guid sessionId) => _races.Values
        .Where(race => race.SessionId == sessionId)
        .Select(BuildRace)
        .OfType<OpenPracticeRace>()
        .OrderBy(race => race.StartUtcTime)
        .ToList();

    private OpenPracticeRace? BuildRace(RaceState race)
    {
        if (!race.StartUtcTime.HasValue)
        {
            return null;
        }

        DateTime utcNow = DateTime.UtcNow;
        OpenPracticeRaceStatus status = race switch
        {
            { CancelledUtcTime: not null } => OpenPracticeRaceStatus.Cancelled,
            { FinishedUtcTime: not null } => OpenPracticeRaceStatus.Finished,
            _ when !race.HasStarted(utcNow) => OpenPracticeRaceStatus.CountingDown,
            _ => OpenPracticeRaceStatus.Running,
        };

        Guid? trackId = _sessionTracks.TryGetValue(race.SessionId, out Guid sessionTrackId) ? sessionTrackId : null;
        bool hasStarted = race.HasStarted(utcNow);

        List<OpenPracticeRacePilot> pilots;
        DateTime? doneUtcTime = null;
        if (hasStarted && trackId.HasValue)
        {
            List<RacePilotTiming> timings = race.Lanes.Select(lane => TimeRacePilot(race, trackId.Value, lane, utcNow, null)).ToList();
            doneUtcTime = GetRaceDoneUtcTime(race.StartUtcTime.Value, timings);

            // Once the race is done the passes of the pilots that were down are held for the marshal to include, rather than counted.
            pilots = timings
                .Select(timing => doneUtcTime.HasValue && !(timing.FinishedUtcTime <= doneUtcTime.Value)
                    ? TimeRacePilot(race, trackId.Value, timing.Lane, utcNow, doneUtcTime).Pilot
                    : timing.Pilot)
                .ToList();
        }
        else
        {
            pilots = race.Lanes
                .Select(lane => new OpenPracticeRacePilot(lane.Lane, lane.PilotId, lane.BandId, lane.FrequencyInMHz, null, [], [], [], false, null, lane.MinimumLapTime, lane.MaximumLapTime, [], null, null))
                .ToList();
        }

        Guid? lapGateTimerId = trackId.HasValue && _trackDetectors.TryGetValue(trackId.Value, out var trackOrdinals)
            ? trackOrdinals.Where(x => x.Value == 0).Select(x => (Guid?)x.Key).FirstOrDefault()
            : null;

        return new OpenPracticeRace(race.RaceId, race.SessionId, race.LapCount, race.Countdown, race.StartUtcTime.Value, race.StartSoftwareTime, race.EndUtcTime, status, pilots, utcNow, lapGateTimerId, doneUtcTime);
    }

    /// <summary>A race pilot's timing, with when they finished and were down, so when the race was done can be worked out.</summary>
    private sealed record RacePilotTiming(OpenPracticeRaceLaneConfiguration Lane, OpenPracticeRacePilot Pilot, DateTime? FinishedUtcTime)
    {
        public bool IsDoneAt(DateTime utcTime) => FinishedUtcTime <= utcTime || Pilot.DownPeriods.Any(x => x.Covers(utcTime));
    }

    /// <summary>
    /// The first moment no pilot was in the air: every pilot had finished or was down at once. It can only be a moment a pilot
    /// finished or went down. Null while any pilot is still racing.
    /// </summary>
    private static DateTime? GetRaceDoneUtcTime(DateTime startUtcTime, IReadOnlyList<RacePilotTiming> timings)
    {
        if (timings.Count == 0)
        {
            return null;
        }

        return timings
            .SelectMany(x => x.Pilot.DownPeriods.Select(period => (DateTime?)period.StartUtcTime).Append(x.FinishedUtcTime))
            .OfType<DateTime>()
            .Where(x => x >= startUtcTime)
            .Order()
            .Cast<DateTime?>()
            .FirstOrDefault(candidate => timings.All(timing => timing.IsDoneAt(candidate!.Value)));
    }

    /// <summary>
    /// Works out the pilot's race from their lap gate detections after the race start: the first counted pass is their whole shot
    /// and each counted pass after it completes a lap.
    /// <para>
    /// Laps are judged only by the lap time limits set for the pilot when the race was set up, never the session's or the pilot's
    /// practice limits, so changing those afterwards can't change the race. A pass under the minimum is ignored and the lap carries
    /// on. The maximum never stops a lap counting: it's how long the pilot can go without a counted pass (from the start to the whole
    /// shot, then from pass to pass) before they're taken to have crashed or landed, so they're down. A down pilot that passes the
    /// gate again is back in the air, and that pass counts as usual (completing the long lap, or as their whole shot). Ending the
    /// pilot's pack during the race puts them down for good. With no maximum, a pilot is never down unless their pack is ended.
    /// </para>
    /// <para>
    /// The race is done once no pilot is in the air (see <see cref="GetRaceDoneUtcTime"/>). Passes after that by a pilot who was
    /// down then (given <paramref name="doneUtcTime"/>) are held rather than counted, unless the marshal has marked them valid. A
    /// detection's validity is only decided automatically until the marshal sets it, so marking a held pass valid includes it, and
    /// invalidating it excludes it, using the same detection status as any other correction.
    /// </para>
    /// <para>
    /// Passes keep counting past the race's lap count (as extra laps) rather than the race stopping at it, so a false detection
    /// that cut a lap short shows up as an extra lap and can be found and invalidated before the race is completed.
    /// Passes after the race ended, or after the pilot's pack was ended, don't count.
    /// </para>
    /// </summary>
    private RacePilotTiming TimeRacePilot(RaceState race, Guid trackId, OpenPracticeRaceLaneConfiguration lane, DateTime utcNow, DateTime? doneUtcTime)
    {
        DateTime startUtcTime = race.StartUtcTime!.Value;
        DateTime? packEndUtcTime = _packEnds.Values
            .Where(x => x.SessionId == race.SessionId && x.PilotId == lane.PilotId && x.UtcTime >= startUtcTime)
            .Where(x => !race.EndUtcTime.HasValue || x.UtcTime <= race.EndUtcTime.Value)
            .Select(x => (DateTime?)x.UtcTime)
            .Min();
        DateTime? stopUtcTime = new[] { race.EndUtcTime, packEndUtcTime }.Where(x => x.HasValue).Min();

        IEnumerable<Detection> lapGatePasses = GetPilotDetections(race.SessionId, trackId, lane.PilotId)
            .Where(x => x.UtcTime >= startUtcTime && (!stopUtcTime.HasValue || x.UtcTime <= stopUtcTime.Value) && IsLapGateDetection(x))
            .OrderBy(x => x.UtcTime);

        TimeSpan RaceTimeOf(Detection detection) => CalculateDuration(null, null, race.StartSoftwareTime, startUtcTime, detection.TimerId, detection.HardwareTime, detection.SoftwareTime, detection.UtcTime);

        Detection? holeshot = null;
        Detection? lapStart = null;
        List<OpenPracticeRaceLap> allLaps = new();
        List<OpenPracticeRacePass> passes = new();
        List<OpenPracticeRaceDownPeriod> downPeriods = new();

        foreach (Detection detection in lapGatePasses)
        {
            bool isAfterRaceDone = doneUtcTime.HasValue && detection.UtcTime > doneUtcTime.Value;

            if (!detection.IsValid)
            {
                passes.Add(new OpenPracticeRacePass(detection, OpenPracticeRacePassType.Invalid, null, null, RaceTimeOf(detection), isAfterRaceDone));
                continue;
            }

            // A pass the marshal has marked valid (including one they added) is included; the rest are held until they do.
            if (isAfterRaceDone && !detection.IsStatusSet)
            {
                passes.Add(new OpenPracticeRacePass(detection, OpenPracticeRacePassType.Held, null, null, RaceTimeOf(detection), isAfterRaceDone));
                continue;
            }

            // Down when the time ran out, back in the air with this pass, which still counts.
            if (lane.MaximumLapTime.HasValue)
            {
                TimeSpan sinceLastPass = lapStart == null ? RaceTimeOf(detection) : CalculateDuration(lapStart, detection);
                if (sinceLastPass > lane.MaximumLapTime.Value)
                {
                    downPeriods.Add(new OpenPracticeRaceDownPeriod((lapStart?.UtcTime ?? startUtcTime) + lane.MaximumLapTime.Value, detection.UtcTime));
                }
            }

            if (lapStart == null)
            {
                holeshot = detection;
                lapStart = detection;
                passes.Add(new OpenPracticeRacePass(detection, OpenPracticeRacePassType.Holeshot, null, null, RaceTimeOf(detection), isAfterRaceDone));
                continue;
            }

            TimeSpan lapTime = CalculateDuration(lapStart, detection);
            if (lane.MinimumLapTime.HasValue && lapTime < lane.MinimumLapTime.Value)
            {
                passes.Add(new OpenPracticeRacePass(detection, OpenPracticeRacePassType.TooShort, null, null, RaceTimeOf(detection), isAfterRaceDone));
                continue;
            }

            OpenPracticeRaceLap lap = new((uint)allLaps.Count + 1, lapStart, detection, lapTime);
            allLaps.Add(lap);
            OpenPracticeRacePassType type = lap.LapNumber <= race.LapCount ? OpenPracticeRacePassType.Lap : OpenPracticeRacePassType.ExtraLap;
            passes.Add(new OpenPracticeRacePass(detection, type, lap.LapNumber, lapTime, RaceTimeOf(detection), isAfterRaceDone));
            lapStart = detection;
        }

        List<OpenPracticeRaceLap> laps = allLaps.Take((int)race.LapCount).ToList();
        List<OpenPracticeRaceLap> extraLaps = allLaps.Skip((int)race.LapCount).ToList();

        bool isFinished = laps.Count >= race.LapCount;
        TimeSpan? raceTime = isFinished ? RaceTimeOf(laps[^1].EndDetection) : null;
        DateTime? finishedUtcTime = isFinished ? laps[^1].EndDetection.UtcTime : null;

        // With no counted pass since, the pilot is down once the maximum has passed: by now, or by when they stopped being timed.
        DateTime? timeoutUtcTime = null;
        if (lane.MaximumLapTime.HasValue)
        {
            DateTime timeout = (lapStart?.UtcTime ?? startUtcTime) + lane.MaximumLapTime.Value;
            if (timeout <= (stopUtcTime ?? utcNow))
            {
                downPeriods.Add(new OpenPracticeRaceDownPeriod(timeout, null));
            }
            else if (!stopUtcTime.HasValue)
            {
                timeoutUtcTime = timeout;
            }
        }
        if (packEndUtcTime.HasValue && !downPeriods.Any(x => x.Covers(packEndUtcTime.Value)))
        {
            downPeriods.Add(new OpenPracticeRaceDownPeriod(packEndUtcTime.Value, null));
        }

        // Once the pilot has finished, or the race is done, there's nothing left for them to race, so running out of time after that
        // doesn't put them down. Going down at the moment the race was done is kept: it's what made the race done.
        DateTime? raceOverUtcTime = new[] { finishedUtcTime, doneUtcTime }.Where(x => x.HasValue).Min();
        if (raceOverUtcTime.HasValue)
        {
            downPeriods.RemoveAll(x => x.StartUtcTime > raceOverUtcTime.Value);
            timeoutUtcTime = null;
        }

        DateTime? downUtcTime = downPeriods.Where(x => !x.EndUtcTime.HasValue).Select(x => (DateTime?)x.StartUtcTime).Min();
        if (downUtcTime.HasValue)
        {
            timeoutUtcTime = null;
        }

        OpenPracticeRacePilot pilot = new(lane.Lane, lane.PilotId, lane.BandId, lane.FrequencyInMHz, holeshot, laps, extraLaps, passes, isFinished, raceTime, lane.MinimumLapTime, lane.MaximumLapTime, downPeriods.OrderBy(x => x.StartUtcTime).ToList(), downUtcTime, timeoutUtcTime);
        return new RacePilotTiming(lane, pilot, finishedUtcTime);
    }
}
