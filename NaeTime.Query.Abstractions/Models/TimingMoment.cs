using System.Diagnostics;

namespace NaeTime.Query.Abstractions.Models;
[DebuggerDisplay("{Type}")]
public record TimingMoment(Guid SessionId, Guid TrackId, Guid PilotId, Guid? MomentId, TimingMoment.TimingMomentType Type, TimeSpan? Duration = null, byte? SplitNumber = null)
{
    public enum TimingMomentType
    {
        LapStarted,
        SplitStarted,
        SplitCompleted,
        SplitSkipped,
        DetectionDiscardedDueToMinimiumLapTime,
        LapCompleted,
        LapInvalidatedDueToMaximumLapTime,
        DetectionDiscardedAsItsInvalid,
        LapStoppedByEndOfPack,
        EndOfPack,
        /// <summary>An impromptu race the pilot is in started while they had no lap in progress. The moment id is the race id.</summary>
        RaceStarted,
        /// <summary>An impromptu race the pilot is in started while they had a lap in progress, which is abandoned. The moment id is the race id.</summary>
        LapStoppedByRaceStart,
    }

    /// <summary>True when this moment marks a race start, so its id is a race rather than a detection.</summary>
    public bool IsRaceStart => Type is TimingMomentType.RaceStarted or TimingMomentType.LapStoppedByRaceStart;

    /// <summary>True when this moment was produced by a split (non lap gate) detector.</summary>
    public bool IsSplit => Type is TimingMomentType.SplitStarted or TimingMomentType.SplitCompleted or TimingMomentType.SplitSkipped;
}
