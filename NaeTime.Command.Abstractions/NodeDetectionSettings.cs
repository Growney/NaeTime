namespace NaeTime.Command.Abstractions;

/// <summary>
/// How a NaeTime node finds passes on a lane (see PeakDetector.h in the comms board firmware). RSSI values are on the node's 0 to 65535 scale.
/// </summary>
/// <param name="IsAutomatic">True: the entry and exit levels follow the lane's floor and typical pass height. False: the lane's entry and exit thresholds are used as set.</param>
/// <param name="EntryPercent">Automatic: a pass starts when RSSI rises this far (1 to 99%) from the floor towards a typical pass peak.</param>
/// <param name="ExitPercent">Automatic: a pass ends when RSSI falls this far (1 to 99%) from its peak back towards the floor. In both modes a pass also has to fall below the level it started at, so it can't end (and another start) while the drone is still over the gate.</param>
/// <param name="AcceptPercent">Automatic: a peak counts as a pass only if it is at least this high (0 to 100%) compared with recent passes.</param>
/// <param name="TimingPercent">The pass time is the middle of the time RSSI spent within this much (0 to 99%) of the pass height below the peak. 0 times the peak itself.</param>
/// <param name="MinimumPeakHeight">Automatic: the smallest rise above the floor that can be a pass. Also stands in for a typical pass until the node has seen one.</param>
/// <param name="PoweredMargin">The floor this far above the empty channel level means a drone is powered on.</param>
/// <param name="FlyingMovement">RSSI moving around by more than this (averaged over a second) means the drone is probably flying.</param>
/// <param name="MergeMilliseconds">A dip below the exit level shorter than this (0 to 2000 ms) doesn't end a pass.</param>
public record NodeDetectionSettings(bool IsAutomatic, byte EntryPercent, byte ExitPercent, byte AcceptPercent, byte TimingPercent, ushort MinimumPeakHeight, ushort PoweredMargin, ushort FlyingMovement, ushort MergeMilliseconds)
{
    /// <summary>The node's defaults.</summary>
    public static NodeDetectionSettings Default { get; } = new(true, 65, 40, 50, 10, 5000, 1000, 400, 250);

    /// <returns>Why the node would reject these settings, or null if they are valid.</returns>
    public string? GetValidationError()
    {
        if (EntryPercent is < 1 or > 99)
        {
            return "Entry must be between 1 and 99%";
        }
        if (ExitPercent is < 1 or > 99)
        {
            return "Exit must be between 1 and 99%";
        }
        if (AcceptPercent > 100)
        {
            return "Accept must be between 0 and 100%";
        }
        if (TimingPercent > 99)
        {
            return "Timing must be between 0 and 99%";
        }
        if (MinimumPeakHeight < 1)
        {
            return "Minimum peak height must be at least 1";
        }
        if (MergeMilliseconds > 2000)
        {
            return "Merge time must be at most 2000 ms";
        }
        return null;
    }
}
