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
    }

    /// <summary>True when this moment was produced by a split (non lap gate) detector.</summary>
    public bool IsSplit => Type is TimingMomentType.SplitStarted or TimingMomentType.SplitCompleted or TimingMomentType.SplitSkipped;
}
