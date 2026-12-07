namespace NaeTime.Query.Abstractions.Models;
/// <param name="LastLapGateDetectionId">
/// The pilot's most recent lap gate detection (valid or not); null when they have none. Split detections are left out as they
/// neither start nor end a lap.
/// </param>
public record SessionPilotTimingInfo(
    IEnumerable<TimingMoment> Moments,
    IDictionary<Guid, Detection> IndexedDetections,
    IEnumerable<IEnumerable<OpenPracticeLap>> LapGroups,
    IDictionary<uint, OpenPracticeLapRecord> LapRecords,
    Guid? LastLapGateDetectionId = null)
{
    public IEnumerable<Detection> Detections => IndexedDetections.Values;

    /// <summary>The pilot's most recent lap gate detection, or null when they have none.</summary>
    public Detection? GetLastLapGateDetection()
        => LastLapGateDetectionId.HasValue && IndexedDetections.TryGetValue(LastLapGateDetectionId.Value, out Detection? detection) ? detection : null;

    /// <summary>
    /// The time of the latest detection made before the pilot's most recent end of pack, or null when they have no pack end.
    /// A lap that started at or before this time was stopped by the pack ending, so it is no longer being timed.
    /// </summary>
    public DateTime? GetLastPackEndCutoff()
    {
        DateTime? cutoff = null;
        DateTime latestDetection = DateTime.MinValue;

        // Moments are in time order, so the detections seen before a pack end moment are the ones made before it.
        foreach (TimingMoment moment in Moments)
        {
            if (moment.Type is TimingMoment.TimingMomentType.EndOfPack or TimingMoment.TimingMomentType.LapStoppedByEndOfPack)
            {
                cutoff = latestDetection;
                continue;
            }

            if (moment.MomentId.HasValue && IndexedDetections.TryGetValue(moment.MomentId.Value, out Detection? detection) && detection.UtcTime > latestDetection)
            {
                latestDetection = detection.UtcTime;
            }
        }

        return cutoff;
    }

    public TimeSpan GetAverageLapDuration()
    {
        if (!LapGroups.Any())
        {
            return TimeSpan.Zero;
        }

        IEnumerable<TimeSpan> lapDurations = LapGroups.SelectMany(group => group.Select(lap => lap.Duration));

        double averageTicks = lapDurations.Average(duration => duration.TotalMilliseconds);

        return TimeSpan.FromMilliseconds(averageTicks);
    }
    public int GetLapCount()
    {
        if (!LapGroups.Any())
        {
            return 0;
        }
        return LapGroups.SelectMany(group => group.Select(lap => lap)).Count();
    }
    public float GetLapStandardDeviation()
    {
        if (!LapGroups.Any())
        {
            return 0f;
        }
        IEnumerable<double> lapDurations = LapGroups.SelectMany(group => group.Select(lap => lap.Duration.TotalMilliseconds));
        double average = lapDurations.Average();
        double sumOfSquaresOfDifferences = lapDurations.Select(val => (val - average) * (val - average)).Sum();
        double standardDeviation = Math.Sqrt(sumOfSquaresOfDifferences / lapDurations.Count());
        return (float)standardDeviation;
    }

    public float GetLapStandardDeviation(float topPercentage)
    {
        if (!LapGroups.Any())
        {
            return 0f;
        }
        IEnumerable<double> lapDurations = LapGroups.SelectMany(group => group.Select(lap => lap.Duration.TotalMilliseconds));
        int countToTake = (int)(lapDurations.Count() * topPercentage);
        var topLapDurations = lapDurations.OrderByDescending(d => d).Take(countToTake);
        if (!topLapDurations.Any())
        {
            return 0f;
        }
        double average = topLapDurations.Average();
        double sumOfSquaresOfDifferences = topLapDurations.Select(val => (val - average) * (val - average)).Sum();
        double standardDeviation = Math.Sqrt(sumOfSquaresOfDifferences / topLapDurations.Count());
        return (float)standardDeviation;
    }
}
