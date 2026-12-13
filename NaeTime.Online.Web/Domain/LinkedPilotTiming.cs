using EventDbLite.Aggregates;
using NaeTime.Query.Abstractions.Models;
using System.Security.Cryptography;

namespace NaeTime.Online.Web.Domain;

/// <summary>
/// A pilot's timing in a linked client session as synced from the device: their detections, laps and timing moments. Each change is
/// only recorded when it's different to what's already here, so the device can send a change again safely; a change that doesn't fit
/// (such as a lap between detections that aren't here) means changes went missing, so it throws <see cref="LinkOutOfStepException"/>.
/// </summary>
public class LinkedPilotTiming : AggregateRoot<Guid>
{
    public const int MaxDetections = 20_000;
    public const int MaxMoments = 50_000;

    private readonly Dictionary<Guid, Detection> _detections = new();
    private readonly Dictionary<(Guid Start, Guid End), LinkedLap> _laps = new();
    private readonly List<TimingMoment> _moments = new();
    private Guid? _lastLapGateDetectionId;

    public Guid LinkId { get; private set; }
    public Guid PilotId { get; private set; }

    public LinkedPilotTiming()
    {
    }

    public LinkedPilotTiming(Guid linkId, Guid pilotId)
    {
        Raise(new LinkedPilotTimingStarted(linkId, pilotId));
    }

    /// <summary>The id of a pilot's timing in a link, which is always the same for the same pilot and link.</summary>
    public static Guid GetId(Guid linkId, Guid pilotId)
    {
        Span<byte> key = stackalloc byte[32];
        linkId.TryWriteBytes(key);
        pilotId.TryWriteBytes(key[16..]);
        return new Guid(SHA256.HashData(key).AsSpan(0, 16));
    }

    /// <summary>Records the detection as it is now: new, or changed.</summary>
    public void RecordDetection(Detection detection)
    {
        if (_detections.TryGetValue(detection.Id, out Detection? current))
        {
            if (current != detection)
            {
                Raise(new LinkedDetectionChanged(LinkId, PilotId, detection));
            }
            return;
        }
        if (_detections.Count >= MaxDetections)
        {
            throw new ArgumentException($"A pilot can have at most {MaxDetections} detections in a session.");
        }
        Raise(new LinkedDetectionRecorded(LinkId, PilotId, detection));
    }

    public void RemoveDetection(Guid detectionId)
    {
        if (_laps.Keys.Any(x => x.Start == detectionId || x.End == detectionId))
        {
            throw new LinkOutOfStepException("A detection was removed that a lap still starts or ends on.");
        }
        if (_detections.ContainsKey(detectionId))
        {
            Raise(new LinkedDetectionRemoved(LinkId, PilotId, detectionId));
        }
    }

    /// <summary>Records the lap as it is now: new, or with a changed time or splits.</summary>
    public void RecordLap(LinkedLap lap)
    {
        if (!_detections.ContainsKey(lap.StartDetectionId) || !_detections.ContainsKey(lap.EndDetectionId))
        {
            throw new LinkOutOfStepException("A lap was sent between detections that haven't been.");
        }
        if (!_laps.TryGetValue((lap.StartDetectionId, lap.EndDetectionId), out LinkedLap? current))
        {
            Raise(new LinkedLapRecorded(LinkId, PilotId, lap));
        }
        else if (!current.IsSameAs(lap))
        {
            Raise(new LinkedLapChanged(LinkId, PilotId, lap));
        }
    }

    public void RemoveLap(Guid startDetectionId, Guid endDetectionId)
    {
        if (_laps.ContainsKey((startDetectionId, endDetectionId)))
        {
            Raise(new LinkedLapRemoved(LinkId, PilotId, startDetectionId, endDetectionId));
        }
    }

    public void ChangeMoments(int from, IReadOnlyList<TimingMoment> moments)
    {
        if (from < 0 || from > _moments.Count)
        {
            throw new LinkOutOfStepException("Timing moments were changed after ones that haven't been sent.");
        }
        if (from + moments.Count > MaxMoments)
        {
            throw new ArgumentException($"A pilot can have at most {MaxMoments} timing moments in a session.");
        }
        if (moments.Any(x => x.PilotId != PilotId))
        {
            throw new ArgumentException("Those timing moments are another pilot's.");
        }
        if (from + moments.Count != _moments.Count || !_moments.Skip(from).SequenceEqual(moments))
        {
            Raise(new LinkedTimingMomentsChanged(LinkId, PilotId, from, moments));
        }
    }

    public void ChangeLastLapGateDetection(Guid? detectionId)
    {
        if (detectionId != _lastLapGateDetectionId)
        {
            Raise(new LinkedLastLapGateDetectionChanged(LinkId, PilotId, detectionId));
        }
    }

    /// <summary>
    /// Makes the pilot's timing match the device's snapshot of it, recording only what's different. Laps go before the detections they
    /// were between, and detections come before the laps between them.
    /// </summary>
    public void ReplaceWith(LinkedPilotTimingSnapshot snapshot)
    {
        foreach ((Guid start, Guid end) in _laps.Keys.Where(x => !snapshot.Laps.ContainsKey(x)).ToList())
        {
            RemoveLap(start, end);
        }
        foreach (Guid detectionId in _detections.Keys.Where(x => !snapshot.Detections.ContainsKey(x)).ToList())
        {
            RemoveDetection(detectionId);
        }
        foreach (Detection detection in snapshot.Detections.Values.OrderBy(x => x.UtcTime).ThenBy(x => x.Id))
        {
            RecordDetection(detection);
        }
        foreach (LinkedLap lap in snapshot.Laps.Values)
        {
            RecordLap(lap);
        }

        // Only from the first moment that's different, as usually it's just the end of the list.
        int from = 0;
        while (from < _moments.Count && from < snapshot.Moments.Count && _moments[from] == snapshot.Moments[from])
        {
            from++;
        }
        if (from < _moments.Count || from < snapshot.Moments.Count)
        {
            ChangeMoments(from, snapshot.Moments.Skip(from).ToList());
        }

        ChangeLastLapGateDetection(snapshot.LastLapGateDetectionId);
    }

    /// <summary>Forgets the pilot's timing, as the device's snapshot of the session has none for them.</summary>
    public void Clear()
    {
        if (_detections.Count > 0 || _laps.Count > 0 || _moments.Count > 0 || _lastLapGateDetectionId != null)
        {
            Raise(new LinkedPilotTimingCleared(LinkId, PilotId));
        }
    }

    private static (Guid, Guid) Key(LinkedLap lap) => (lap.StartDetectionId, lap.EndDetectionId);

    private void When(LinkedPilotTimingStarted started)
    {
        Id = GetId(started.LinkId, started.PilotId);
        LinkId = started.LinkId;
        PilotId = started.PilotId;
    }

    private void When(LinkedDetectionRecorded recorded) => _detections[recorded.Detection.Id] = recorded.Detection;
    private void When(LinkedDetectionChanged changed) => _detections[changed.Detection.Id] = changed.Detection;
    private void When(LinkedDetectionRemoved removed) => _detections.Remove(removed.DetectionId);
    private void When(LinkedLapRecorded recorded) => _laps[Key(recorded.Lap)] = recorded.Lap;
    private void When(LinkedLapChanged changed) => _laps[Key(changed.Lap)] = changed.Lap;
    private void When(LinkedLapRemoved removed) => _laps.Remove((removed.StartDetectionId, removed.EndDetectionId));

    private void When(LinkedTimingMomentsChanged changed)
    {
        _moments.RemoveRange(changed.From, _moments.Count - changed.From);
        _moments.AddRange(changed.Moments);
    }

    private void When(LinkedLastLapGateDetectionChanged changed) => _lastLapGateDetectionId = changed.DetectionId;

    private void When(LinkedPilotTimingCleared _)
    {
        _detections.Clear();
        _laps.Clear();
        _moments.Clear();
        _lastLapGateDetectionId = null;
    }
}
