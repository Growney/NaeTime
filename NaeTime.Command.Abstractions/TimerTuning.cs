namespace NaeTime.Command.Abstractions;

// Timer tuning, as set in tuning profiles. A null value isn't set at that level, so the level below it applies: a pilot,
// then a timer or timer lane, then the profile's defaults, then the built-in defaults.

/// <summary>
/// How a NaeTime node lane finds passes: its <see cref="NodeDetectionSettings"/> and the entry and exit thresholds it uses when
/// it isn't automatic. See <see cref="NodeDetectionSettings"/> for what each value means.
/// </summary>
public record NodeLaneTuning(bool? IsAutomatic = null, byte? EntryPercent = null, byte? ExitPercent = null, byte? AcceptPercent = null, byte? TimingPercent = null,
    ushort? MinimumPeakHeight = null, ushort? PoweredMargin = null, ushort? FlyingMovement = null, ushort? MergeMilliseconds = null,
    ushort? EntryThreshold = null, ushort? ExitThreshold = null)
{
    /// <returns>Why the node would reject the values that are set, or null if they are valid.</returns>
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

/// <summary>An ImmersionRC LapRF lane's gain and pass threshold.</summary>
public record LapRFLaneTuning(ushort? Gain = null, float? Threshold = null)
{
    /// <returns>Why the values that are set aren't valid, or null if they are.</returns>
    public string? GetValidationError()
    {
        if (Threshold is float threshold && (!float.IsFinite(threshold) || threshold < 0))
        {
            return "Threshold must be 0 or more";
        }
        return null;
    }
}

/// <summary>An FPVGate lane's Enter At and Exit At levels, on the gate's 0-255 RSSI scale.</summary>
public record GateLaneTuning(byte? EntryThreshold = null, byte? ExitThreshold = null)
{
    /// <returns>Why the values that are set aren't valid, or null if they are.</returns>
    public string? GetValidationError()
    {
        // Only checked when both are set at the same level; either can be inherited from a level below
        if (EntryThreshold is byte entry && ExitThreshold is byte exit && exit >= entry)
        {
            return "Exit threshold must be below the entry threshold";
        }
        return null;
    }
}

/// <summary>Settings for a whole NaeTime node.</summary>
/// <param name="AdcAttenuation">Attenuation of every lane's RSSI ADC: 0 = 0dB, 1 = 2.5dB, 2 = 6dB, 3 = 11dB.</param>
public record NodeTuning(byte? AdcAttenuation = null)
{
    /// <returns>Why the values that are set aren't valid, or null if they are.</returns>
    public string? GetValidationError()
    {
        if (AdcAttenuation > 3)
        {
            return "Attenuation must be between 0 and 3";
        }
        return null;
    }
}
