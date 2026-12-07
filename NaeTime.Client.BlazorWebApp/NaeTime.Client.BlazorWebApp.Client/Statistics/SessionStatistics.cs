using NaeTime.Client.BlazorWebApp.Client.Components.Charts;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Statistics;

public record PilotAward(Guid PilotId, string Value);

/// <summary>The fastest time through a split in the session and who set it.</summary>
public record SplitLeader(byte SplitNumber, TimeSpan Best, Guid PilotId, TimeSpan Average, int PilotCount);

public class SessionStatistics
{
    /// <summary>Minimum laps before a pilot qualifies for the consistency award/ranking.</summary>
    public const int MinimumLapsForConsistency = 5;
    /// <summary>Minimum laps before a pilot qualifies for the most improved award.</summary>
    public const int MinimumLapsForImprovement = 6;

    private readonly SessionTimingInformation _info;

    public IReadOnlyList<Guid> PilotOrder { get; }
    public IReadOnlyDictionary<Guid, PilotSessionStatistics> Pilots { get; }

    public IEnumerable<PilotSessionStatistics> PilotsWithLaps => PilotOrder.Select(x => Pilots[x]).Where(x => x.HasLaps);

    public int TotalLaps => Pilots.Values.Sum(x => x.LapCount);
    public TimeSpan TotalFlightTime => TimeSpan.FromTicks(Pilots.Values.Sum(x => x.TotalFlightTime.Ticks));
    public TimeSpan? AverageLap
    {
        get
        {
            List<LapEntry> laps = Pilots.Values.SelectMany(x => x.Laps).ToList();
            return laps.Count == 0 ? null : TimeSpan.FromMilliseconds(laps.Average(x => x.Duration.TotalMilliseconds));
        }
    }
    public int ActivePilotCount => PilotsWithLaps.Count();

    /// <summary>The fastest lap and fastest time through each split by anyone in the session.</summary>
    public SessionTimingBests Bests { get; }
    /// <summary>The fastest time through each split, and who set it. Empty when the track only has a lap gate.</summary>
    public IReadOnlyList<SplitLeader> SplitLeaders { get; }
    public bool HasSplits => SplitLeaders.Count > 0;
    public byte SplitCount => HasSplits ? SplitLeaders.Max(x => x.SplitNumber) : (byte)0;

    /// <summary>
    /// The best time through every split added together, whoever set them. Only available once someone has completed a
    /// lap with every split timed.
    /// </summary>
    public TimeSpan? IdealLap => HasSplits && SplitLeaders.Count == SplitCount && Pilots.Values.Any(x => x.TheoreticalBest.HasValue)
        ? TimeSpan.FromTicks(SplitLeaders.Sum(x => x.Best.Ticks))
        : null;

    private SessionStatistics(IReadOnlyList<Guid> pilotOrder, SessionTimingInformation info)
    {
        _info = info;
        PilotOrder = pilotOrder;
        Pilots = pilotOrder.ToDictionary(x => x, x => PilotSessionStatistics.Calculate(x, info));
        Bests = SessionTimingBests.Calculate(info);
        SplitLeaders = Pilots.Values
            .SelectMany(pilot => pilot.Splits.Select(split => (pilot.PilotId, split)))
            .GroupBy(x => x.split.SplitNumber)
            .OrderBy(x => x.Key)
            .Select(group =>
            {
                (Guid pilotId, SplitStatistics best) = group.OrderBy(x => x.split.Best).First();
                double average = group.Sum(x => x.split.Average.TotalMilliseconds * x.split.Count) / group.Sum(x => x.split.Count);
                return new SplitLeader(group.Key, best.Best, pilotId, TimeSpan.FromMilliseconds(average), group.Count());
            })
            .ToList();
    }

    /// <summary>1-based position of the pilot's best time through a split among everyone who has timed it, or null.</summary>
    public int? GetSplitRank(Guid pilotId, byte splitNumber)
        => RankBy(pilotId, Pilots.Values.Where(x => x.GetSplit(splitNumber) != null), x => x.GetSplit(splitNumber)!.Best.TotalMilliseconds);

    /// <summary>Ranks a time through a split against the pilot's own best and the session best for that split.</summary>
    public TimingRank RankSplit(Guid pilotId, byte splitNumber, TimeSpan? duration)
        => TimingRanks.Rank(duration, Pilots.TryGetValue(pilotId, out PilotSessionStatistics? pilot) ? pilot.GetSplit(splitNumber)?.Best : null, Bests.GetBestSplit(splitNumber));

    /// <summary>The split segments of one of the pilot's laps, coloured against their own and the session's bests.</summary>
    public IReadOnlyList<SplitBarSegment> GetLapSegments(Guid pilotId, LapEntry lap)
        => Enumerable.Range(1, SplitCount)
            .Select(number =>
            {
                TimeSpan? duration = lap.GetSplit((byte)number);
                return new SplitBarSegment((byte)number, duration, RankSplit(pilotId, (byte)number, duration));
            })
            .ToList();

    /// <summary>The pilot's best time through every split, purple where it is also the session best.</summary>
    public IReadOnlyList<SplitBarSegment> GetBestSplitSegments(Guid pilotId)
        => Enumerable.Range(1, SplitCount)
            .Select(number =>
            {
                byte splitNumber = (byte)number;
                TimeSpan? best = Pilots.TryGetValue(pilotId, out PilotSessionStatistics? pilot) ? pilot.GetSplit(splitNumber)?.Best : null;
                int? rank = GetSplitRank(pilotId, splitNumber);
                string tooltip = best.HasValue
                    ? $"Split {splitNumber}: {LapTimeFormat.Format(best)} · {LapTimeFormat.Ordinal(rank ?? 0)} of {Pilots.Values.Count(x => x.GetSplit(splitNumber) != null)}"
                    : $"Split {splitNumber}: not timed";
                return new SplitBarSegment(splitNumber, best, RankSplit(pilotId, splitNumber, best), tooltip);
            })
            .ToList();

    /// <summary>Ranks a lap time against the pilot's own best and the session's fastest lap.</summary>
    public TimingRank RankLap(Guid pilotId, TimeSpan? duration)
        => TimingRanks.Rank(duration, Pilots.TryGetValue(pilotId, out PilotSessionStatistics? pilot) ? pilot.Best : null, Bests.BestLap);

    public static SessionStatistics Calculate(IEnumerable<Guid> attendingPilots, SessionTimingInformation info)
    {
        // Attending pilots first (stable order), then anyone else who has timing data on this session.
        List<Guid> order = attendingPilots.Distinct().ToList();
        order.AddRange(info.PilotLapGroups.Keys.Where(x => !order.Contains(x)));
        return new SessionStatistics(order, info);
    }

    public OpenPracticeLapRecord? GetSessionRecord(uint lapCount)
    {
        if (!_info.SessionLapRecords.TryGetValue(lapCount, out var records))
        {
            return null;
        }
        return records.OrderBy(x => x.Record).FirstOrDefault();
    }

    /// <summary>1-based leaderboard position of the pilot for N consecutive laps, or null.</summary>
    public int? GetRank(Guid pilotId, uint lapCount)
    {
        if (!_info.SessionLapRecords.TryGetValue(lapCount, out var records))
        {
            return null;
        }
        List<OpenPracticeLapRecord> ordered = records.OrderBy(x => x.Record).ToList();
        int index = ordered.FindIndex(x => x.PilotId == pilotId);
        return index < 0 ? null : index + 1;
    }

    public int GetRecordEntrantCount(uint lapCount) => _info.SessionLapRecords.TryGetValue(lapCount, out var records) ? records.Count() : 0;

    public int? GetLapCountRank(Guid pilotId) => RankBy(pilotId, PilotsWithLaps, x => -x.LapCount);

    public int? GetConsistencyRank(Guid pilotId) =>
        RankBy(pilotId, PilotsWithLaps.Where(x => x.LapCount >= MinimumLapsForConsistency && x.Consistency.HasValue), x => -x.Consistency!.Value);

    public int ConsistencyEntrantCount => PilotsWithLaps.Count(x => x.LapCount >= MinimumLapsForConsistency && x.Consistency.HasValue);

    private static int? RankBy(Guid pilotId, IEnumerable<PilotSessionStatistics> pilots, Func<PilotSessionStatistics, double> key)
    {
        List<PilotSessionStatistics> ordered = pilots.OrderBy(key).ToList();
        int index = ordered.FindIndex(x => x.PilotId == pilotId);
        return index < 0 ? null : index + 1;
    }

    public PilotAward? FastestLap
    {
        get
        {
            OpenPracticeLapRecord? record = GetSessionRecord(1);
            return record == null ? null : new PilotAward(record.PilotId, LapTimeFormat.Format(record.Record));
        }
    }

    public PilotAward? FastestThreeLaps
    {
        get
        {
            OpenPracticeLapRecord? record = GetSessionRecord(3);
            return record == null ? null : new PilotAward(record.PilotId, LapTimeFormat.Format(record.Record));
        }
    }

    public PilotAward? MostLaps
    {
        get
        {
            PilotSessionStatistics? pilot = PilotsWithLaps.OrderByDescending(x => x.LapCount).FirstOrDefault();
            return pilot == null ? null : new PilotAward(pilot.PilotId, $"{pilot.LapCount} laps");
        }
    }

    public PilotAward? MostConsistent
    {
        get
        {
            PilotSessionStatistics? pilot = PilotsWithLaps
                .Where(x => x.LapCount >= MinimumLapsForConsistency && x.Consistency.HasValue)
                .OrderByDescending(x => x.Consistency)
                .FirstOrDefault();
            return pilot == null ? null : new PilotAward(pilot.PilotId, $"{pilot.Consistency:0.0}%");
        }
    }

    public PilotAward? MostImproved
    {
        get
        {
            PilotSessionStatistics? pilot = PilotsWithLaps
                .Where(x => x.LapCount >= MinimumLapsForImprovement && x.Improvement > 0)
                .OrderByDescending(x => x.Improvement)
                .FirstOrDefault();
            return pilot == null ? null : new PilotAward(pilot.PilotId, $"{pilot.Improvement:0.0}% faster");
        }
    }

    public PilotAward? LongestRun
    {
        get
        {
            PilotSessionStatistics? pilot = PilotsWithLaps.OrderByDescending(x => x.LongestRun).FirstOrDefault();
            return pilot == null ? null : new PilotAward(pilot.PilotId, $"{pilot.LongestRun} laps in a row");
        }
    }

    public PilotAward? InForm
    {
        get
        {
            PilotSessionStatistics? pilot = PilotsWithLaps
                .Where(x => x.RecentLapCount >= PilotSessionStatistics.RecentWindow)
                .OrderBy(x => x.RecentAverage)
                .FirstOrDefault();
            return pilot == null ? null : new PilotAward(pilot.PilotId, $"{LapTimeFormat.Format(pilot.RecentAverage)} avg, last {PilotSessionStatistics.RecentWindow}");
        }
    }
}
