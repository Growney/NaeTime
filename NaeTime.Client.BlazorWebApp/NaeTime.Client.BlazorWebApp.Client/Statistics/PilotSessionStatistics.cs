using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Statistics;

/// <summary>A single lap placed in the context of the pilot's whole session.</summary>
public record LapEntry(int Number, int RunNumber, int LapInRun, OpenPracticeLap Lap, bool IsPersonalBest)
{
    public TimeSpan Duration => Lap.Duration;
    public DateTime StartUtc => Lap.StartDetection.UtcTime;
    public DateTime EndUtc => Lap.EndDetection.UtcTime;
    public TimeSpan? GetSplit(byte splitNumber) => Lap.Splits?.FirstOrDefault(x => x.SplitNumber == splitNumber)?.Duration;
}

/// <summary>Statistics for one split (the section of track between two consecutive detectors).</summary>
public record SplitStatistics(byte SplitNumber, int Count, TimeSpan Best, TimeSpan Average, TimeSpan Worst, TimeSpan? StandardDeviation, double? Consistency);

/// <summary>A run is an unbroken group of consecutive laps.</summary>
public record RunStatistics(int Number, IReadOnlyList<LapEntry> Laps, TimeSpan Best, TimeSpan Average, TimeSpan? StandardDeviation, double? Consistency)
{
    public DateTime StartUtc => Laps[0].StartUtc;
    public DateTime EndUtc => Laps[^1].EndUtc;
    public TimeSpan TotalTime => TimeSpan.FromTicks(Laps.Sum(x => x.Duration.Ticks));
}

public class PilotSessionStatistics
{
    public Guid PilotId { get; init; }
    public IReadOnlyList<LapEntry> Laps { get; init; } = Array.Empty<LapEntry>();
    public IReadOnlyList<RunStatistics> Runs { get; init; } = Array.Empty<RunStatistics>();
    public IReadOnlyDictionary<uint, TimeSpan> ConsecutiveRecords { get; init; } = new Dictionary<uint, TimeSpan>();

    public int LapCount => Laps.Count;
    public bool HasLaps => Laps.Count > 0;

    public TimeSpan? Best { get; init; }
    public TimeSpan? Worst { get; init; }
    public TimeSpan? Average { get; init; }
    public TimeSpan? Median { get; init; }
    public TimeSpan? LowerQuartile { get; init; }
    public TimeSpan? UpperQuartile { get; init; }
    public TimeSpan? WhiskerLow { get; init; }
    public TimeSpan? WhiskerHigh { get; init; }
    public TimeSpan? StandardDeviation { get; init; }
    /// <summary>100 - coefficient of variation (as a percentage). 100 = every lap identical.</summary>
    public double? Consistency { get; init; }
    public TimeSpan TotalFlightTime { get; init; }

    /// <summary>Percentage the second half of the session's laps are faster than the first half. Positive = improving.</summary>
    public double? Improvement { get; init; }
    /// <summary>Linear-regression slope of lap time against lap number, in milliseconds per lap. Negative = getting faster.</summary>
    public double? TrendMillisecondsPerLap { get; init; }
    public TimeSpan? RecentAverage { get; init; }
    public int RecentLapCount { get; init; }
    public int NearBestLapCount { get; init; }
    public double? NearBestPercentage => LapCount == 0 ? null : 100.0 * NearBestLapCount / LapCount;
    public int PersonalBestCount => Laps.Count(x => x.IsPersonalBest);
    public int LongestRun => Runs.Count == 0 ? 0 : Runs.Max(x => x.Laps.Count);

    /// <summary>Per split statistics, ordered by split number. Empty when the track only has a lap gate.</summary>
    public IReadOnlyList<SplitStatistics> Splits { get; init; } = Array.Empty<SplitStatistics>();
    public bool HasSplits => Splits.Count > 0;
    public SplitStatistics? GetSplit(byte splitNumber) => Splits.FirstOrDefault(x => x.SplitNumber == splitNumber);
    /// <summary>The pilot's fastest lap.</summary>
    public LapEntry? BestLap => HasLaps ? Laps.MinBy(x => x.Duration) : null;
    /// <summary>The highest split number seen; the number of splits in a full lap.</summary>
    public byte SplitCount => HasSplits ? Splits.Max(x => x.SplitNumber) : (byte)0;
    /// <summary>Sum of the best time for every split. Only available once a lap has been completed with every split timed.</summary>
    public TimeSpan? TheoreticalBest => HasSplits && Laps.Any(x => x.Lap.Splits?.Count == SplitCount && Splits.Count == SplitCount)
        ? TimeSpan.FromTicks(Splits.Sum(x => x.Best.Ticks))
        : null;

    public int DetectionCount { get; init; }
    public int DiscardedDetections { get; init; }
    public int InvalidatedLaps { get; init; }

    public DateTime? FirstLapUtc => HasLaps ? Laps[0].StartUtc : null;
    public DateTime? LastLapUtc => HasLaps ? Laps[^1].EndUtc : null;

    public const double NearBestThreshold = 0.02;
    public const int RecentWindow = 5;

    public TimeSpan? GetConsecutiveRecord(uint lapCount) => ConsecutiveRecords.TryGetValue(lapCount, out TimeSpan value) ? value : null;

    public static PilotSessionStatistics Calculate(Guid pilotId, SessionTimingInformation info)
    {
        IEnumerable<IEnumerable<OpenPracticeLap>> groups = info.PilotLapGroups.TryGetValue(pilotId, out var g) ? g : Enumerable.Empty<IEnumerable<OpenPracticeLap>>();

        List<List<OpenPracticeLap>> orderedGroups = groups
            .Select(x => x.OrderBy(l => l.EndDetection.UtcTime).ToList())
            .Where(x => x.Count > 0)
            .OrderBy(x => x[0].StartDetection.UtcTime)
            .ToList();

        List<LapEntry> laps = new();
        List<RunStatistics> runs = new();
        TimeSpan? runningBest = null;
        int lapNumber = 0;
        for (int runIndex = 0; runIndex < orderedGroups.Count; runIndex++)
        {
            List<LapEntry> runLaps = new();
            for (int i = 0; i < orderedGroups[runIndex].Count; i++)
            {
                OpenPracticeLap lap = orderedGroups[runIndex][i];
                bool isPb = runningBest == null || lap.Duration < runningBest;
                if (isPb)
                {
                    runningBest = lap.Duration;
                }
                lapNumber++;
                LapEntry entry = new(lapNumber, runIndex + 1, i + 1, lap, isPb);
                laps.Add(entry);
                runLaps.Add(entry);
            }

            double[] runMs = runLaps.Select(x => x.Duration.TotalMilliseconds).ToArray();
            double runAverage = runMs.Average();
            double? runStd = runMs.Length > 1 ? StdDev(runMs) : null;
            runs.Add(new RunStatistics(runIndex + 1, runLaps,
                runLaps.Min(x => x.Duration),
                TimeSpan.FromMilliseconds(runAverage),
                runStd.HasValue ? TimeSpan.FromMilliseconds(runStd.Value) : null,
                runStd.HasValue ? ConsistencyScore(runStd.Value, runAverage) : null));
        }

        Dictionary<uint, TimeSpan> records = info.PilotLapRecords.TryGetValue(pilotId, out var r)
            ? r.ToDictionary(x => x.Key, x => x.Value.Record)
            : new Dictionary<uint, TimeSpan>();

        IEnumerable<TimingMoment> moments = info.Moments.TryGetValue(pilotId, out var m) ? m : Enumerable.Empty<TimingMoment>();
        int discarded = moments.Count(x => x.Type == TimingMoment.TimingMomentType.DetectionDiscardedDueToMinimiumLapTime);
        int invalidated = moments.Count(x => x.Type == TimingMoment.TimingMomentType.LapInvalidatedDueToMaximumLapTime);
        int detections = info.PilotDetections.TryGetValue(pilotId, out var d) ? d.Count : 0;
        // Splits completed during laps that were later abandoned (end of pack / too long) still count towards split stats.
        IReadOnlyList<SplitStatistics> splits = CalculateSplits(moments);

        if (laps.Count == 0)
        {
            return new PilotSessionStatistics
            {
                PilotId = pilotId,
                Splits = splits,
                ConsecutiveRecords = records,
                DetectionCount = detections,
                DiscardedDetections = discarded,
                InvalidatedLaps = invalidated,
            };
        }

        double[] ms = laps.Select(x => x.Duration.TotalMilliseconds).ToArray();
        double[] sorted = ms.OrderBy(x => x).ToArray();
        double mean = ms.Average();
        double? std = ms.Length > 1 ? StdDev(ms) : null;
        double q1 = Quantile(sorted, 0.25);
        double q3 = Quantile(sorted, 0.75);
        double iqr = q3 - q1;
        double whiskerLow = sorted.First(x => x >= q1 - 1.5 * iqr);
        double whiskerHigh = sorted.Last(x => x <= q3 + 1.5 * iqr);
        double best = sorted[0];

        double? improvement = null;
        if (ms.Length >= 4)
        {
            int half = ms.Length / 2;
            double firstHalf = ms.Take(half).Average();
            double secondHalf = ms.Skip(ms.Length - half).Average();
            improvement = 100.0 * (firstHalf - secondHalf) / firstHalf;
        }

        double? trend = null;
        if (ms.Length >= 3)
        {
            double xMean = (ms.Length + 1) / 2.0;
            double num = 0, den = 0;
            for (int i = 0; i < ms.Length; i++)
            {
                double dx = (i + 1) - xMean;
                num += dx * (ms[i] - mean);
                den += dx * dx;
            }
            trend = den == 0 ? null : num / den;
        }

        int recentCount = Math.Min(RecentWindow, ms.Length);

        return new PilotSessionStatistics
        {
            PilotId = pilotId,
            Laps = laps,
            Runs = runs,
            Splits = splits,
            ConsecutiveRecords = records,
            Best = TimeSpan.FromMilliseconds(best),
            Worst = TimeSpan.FromMilliseconds(sorted[^1]),
            Average = TimeSpan.FromMilliseconds(mean),
            Median = TimeSpan.FromMilliseconds(Quantile(sorted, 0.5)),
            LowerQuartile = TimeSpan.FromMilliseconds(q1),
            UpperQuartile = TimeSpan.FromMilliseconds(q3),
            WhiskerLow = TimeSpan.FromMilliseconds(whiskerLow),
            WhiskerHigh = TimeSpan.FromMilliseconds(whiskerHigh),
            StandardDeviation = std.HasValue ? TimeSpan.FromMilliseconds(std.Value) : null,
            Consistency = std.HasValue ? ConsistencyScore(std.Value, mean) : null,
            TotalFlightTime = TimeSpan.FromMilliseconds(ms.Sum()),
            Improvement = improvement,
            TrendMillisecondsPerLap = trend,
            RecentAverage = TimeSpan.FromMilliseconds(ms.Skip(ms.Length - recentCount).Average()),
            RecentLapCount = recentCount,
            NearBestLapCount = ms.Count(x => x <= best * (1 + NearBestThreshold)),
            DetectionCount = detections,
            DiscardedDetections = discarded,
            InvalidatedLaps = invalidated,
        };
    }

    /// <summary>Rolling mean of the previous <paramref name="window"/> laps (fewer at the start).</summary>
    public IReadOnlyList<TimeSpan> RollingAverage(int window)
    {
        List<TimeSpan> result = new(Laps.Count);
        for (int i = 0; i < Laps.Count; i++)
        {
            int start = Math.Max(0, i - window + 1);
            double avg = Laps.Skip(start).Take(i - start + 1).Average(x => x.Duration.TotalMilliseconds);
            result.Add(TimeSpan.FromMilliseconds(avg));
        }
        return result;
    }

    private static IReadOnlyList<SplitStatistics> CalculateSplits(IEnumerable<TimingMoment> moments)
        => moments
            .Where(x => x.Type == TimingMoment.TimingMomentType.SplitCompleted && x.Duration.HasValue && x.SplitNumber.HasValue)
            .GroupBy(x => x.SplitNumber!.Value)
            .OrderBy(x => x.Key)
            .Select(group =>
            {
                double[] splitMs = group.Select(x => x.Duration!.Value.TotalMilliseconds).ToArray();
                double average = splitMs.Average();
                double? std = splitMs.Length > 1 ? StdDev(splitMs) : null;
                return new SplitStatistics(group.Key, splitMs.Length,
                    TimeSpan.FromMilliseconds(splitMs.Min()),
                    TimeSpan.FromMilliseconds(average),
                    TimeSpan.FromMilliseconds(splitMs.Max()),
                    std.HasValue ? TimeSpan.FromMilliseconds(std.Value) : null,
                    std.HasValue ? ConsistencyScore(std.Value, average) : null);
            })
            .ToList();

    private static double ConsistencyScore(double std, double mean) => mean <= 0 ? 0 : Math.Max(0, 100.0 - 100.0 * std / mean);

    private static double StdDev(IReadOnlyCollection<double> values)
    {
        double mean = values.Average();
        return Math.Sqrt(values.Sum(x => (x - mean) * (x - mean)) / values.Count);
    }

    private static double Quantile(double[] sorted, double q)
    {
        if (sorted.Length == 1)
        {
            return sorted[0];
        }
        double pos = (sorted.Length - 1) * q;
        int lower = (int)Math.Floor(pos);
        int upper = (int)Math.Ceiling(pos);
        return sorted[lower] + (sorted[upper] - sorted[lower]) * (pos - lower);
    }
}
