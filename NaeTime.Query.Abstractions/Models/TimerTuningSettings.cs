namespace NaeTime.Query.Abstractions.Models;

// Timer tuning, as kept in tuning profiles. A null value isn't set at that level, so the level below it applies: a pilot,
// then a timer or timer lane, then the profile's defaults, then the built-in defaults (BuiltIn, which sets every value).

/// <summary>
/// How a NaeTime node lane finds passes: its detection settings and the entry and exit thresholds it uses when it isn't automatic.
/// See NodeDetectionSettings in NaeTime.Command.Abstractions for what each value means.
/// </summary>
public record NaeTimeNodeLaneTuningSettings(bool? IsAutomatic = null, byte? EntryPercent = null, byte? ExitPercent = null, byte? AcceptPercent = null, byte? TimingPercent = null,
    ushort? MinimumPeakHeight = null, ushort? PoweredMargin = null, ushort? FlyingMovement = null, ushort? MergeMilliseconds = null,
    ushort? EntryThreshold = null, ushort? ExitThreshold = null)
{
    /// <summary>The node's own defaults (as NodeDetectionSettings.Default), and the thresholds the firmware starts with.</summary>
    public static NaeTimeNodeLaneTuningSettings BuiltIn { get; } = new(true, 65, 40, 50, 10, 5000, 1000, 400, 250, 60000, 60000);

    public static NaeTimeNodeLaneTuningSettings Empty { get; } = new();

    public bool IsEmpty => this == Empty;

    public bool IsComplete => IsAutomatic.HasValue && EntryPercent.HasValue && ExitPercent.HasValue && AcceptPercent.HasValue && TimingPercent.HasValue
        && MinimumPeakHeight.HasValue && PoweredMargin.HasValue && FlyingMovement.HasValue && MergeMilliseconds.HasValue
        && EntryThreshold.HasValue && ExitThreshold.HasValue;

    /// <summary>These values, with any that aren't set taken from <paramref name="lower"/>.</summary>
    public NaeTimeNodeLaneTuningSettings Over(NaeTimeNodeLaneTuningSettings lower) => new(
        IsAutomatic ?? lower.IsAutomatic, EntryPercent ?? lower.EntryPercent, ExitPercent ?? lower.ExitPercent, AcceptPercent ?? lower.AcceptPercent,
        TimingPercent ?? lower.TimingPercent, MinimumPeakHeight ?? lower.MinimumPeakHeight, PoweredMargin ?? lower.PoweredMargin,
        FlyingMovement ?? lower.FlyingMovement, MergeMilliseconds ?? lower.MergeMilliseconds, EntryThreshold ?? lower.EntryThreshold,
        ExitThreshold ?? lower.ExitThreshold);

    /// <summary>Only the values that are different from <paramref name="original"/>.</summary>
    public NaeTimeNodeLaneTuningSettings ChangedFrom(NaeTimeNodeLaneTuningSettings original) => new(
        Changed(IsAutomatic, original.IsAutomatic), Changed(EntryPercent, original.EntryPercent), Changed(ExitPercent, original.ExitPercent),
        Changed(AcceptPercent, original.AcceptPercent), Changed(TimingPercent, original.TimingPercent), Changed(MinimumPeakHeight, original.MinimumPeakHeight),
        Changed(PoweredMargin, original.PoweredMargin), Changed(FlyingMovement, original.FlyingMovement), Changed(MergeMilliseconds, original.MergeMilliseconds),
        Changed(EntryThreshold, original.EntryThreshold), Changed(ExitThreshold, original.ExitThreshold));

    /// <returns>The detection settings, which needs every one of them set (see <see cref="IsComplete"/>).</returns>
    public NaeTimeNodeDetectionSettings ToDetectionSettings()
    {
        if (!IsComplete)
        {
            throw new InvalidOperationException("Every value has to be set to make the node's detection settings");
        }
        return new(IsAutomatic!.Value, EntryPercent!.Value, ExitPercent!.Value, AcceptPercent!.Value, TimingPercent!.Value, MinimumPeakHeight!.Value,
            PoweredMargin!.Value, FlyingMovement!.Value, MergeMilliseconds!.Value);
    }

    internal static T? Changed<T>(T? value, T? original) where T : struct => Equals(value, original) ? null : value;
}

/// <summary>An ImmersionRC LapRF lane's gain and pass threshold.</summary>
public record ImmersionRCLapRFLaneTuningSettings(ushort? Gain = null, float? Threshold = null)
{
    public static ImmersionRCLapRFLaneTuningSettings BuiltIn { get; } = new(59, 800);

    public static ImmersionRCLapRFLaneTuningSettings Empty { get; } = new();

    public bool IsEmpty => this == Empty;

    /// <summary>These values, with any that aren't set taken from <paramref name="lower"/>.</summary>
    public ImmersionRCLapRFLaneTuningSettings Over(ImmersionRCLapRFLaneTuningSettings lower) => new(Gain ?? lower.Gain, Threshold ?? lower.Threshold);

    /// <summary>Only the values that are different from <paramref name="original"/>.</summary>
    public ImmersionRCLapRFLaneTuningSettings ChangedFrom(ImmersionRCLapRFLaneTuningSettings original)
        => new(NaeTimeNodeLaneTuningSettings.Changed(Gain, original.Gain), NaeTimeNodeLaneTuningSettings.Changed(Threshold, original.Threshold));
}

/// <summary>An FPVGate lane's Enter At and Exit At levels, on the gate's 0-255 RSSI scale.</summary>
public record FPVGateLaneTuningSettings(byte? EntryThreshold = null, byte? ExitThreshold = null)
{
    /// <summary>The levels the gate's firmware starts with.</summary>
    public static FPVGateLaneTuningSettings BuiltIn { get; } = new(72, 68);

    public static FPVGateLaneTuningSettings Empty { get; } = new();

    public bool IsEmpty => this == Empty;

    /// <summary>These values, with any that aren't set taken from <paramref name="lower"/>.</summary>
    public FPVGateLaneTuningSettings Over(FPVGateLaneTuningSettings lower) => new(EntryThreshold ?? lower.EntryThreshold, ExitThreshold ?? lower.ExitThreshold);

    /// <summary>Only the values that are different from <paramref name="original"/>.</summary>
    public FPVGateLaneTuningSettings ChangedFrom(FPVGateLaneTuningSettings original)
        => new(NaeTimeNodeLaneTuningSettings.Changed(EntryThreshold, original.EntryThreshold), NaeTimeNodeLaneTuningSettings.Changed(ExitThreshold, original.ExitThreshold));
}

/// <summary>Settings for a whole NaeTime node.</summary>
/// <param name="AdcAttenuation">Attenuation of every lane's RSSI ADC: 0 = 0dB, 1 = 2.5dB, 2 = 6dB, 3 = 11dB.</param>
public record NaeTimeNodeTuningSettings(byte? AdcAttenuation = null)
{
    /// <summary>The firmware's defaults.</summary>
    public static NaeTimeNodeTuningSettings BuiltIn { get; } = new(3);

    public static NaeTimeNodeTuningSettings Empty { get; } = new();

    public bool IsEmpty => this == Empty;

    /// <summary>These values, with any that aren't set taken from <paramref name="lower"/>.</summary>
    public NaeTimeNodeTuningSettings Over(NaeTimeNodeTuningSettings lower) => new(AdcAttenuation ?? lower.AdcAttenuation);

    /// <summary>Only the values that are different from <paramref name="original"/>.</summary>
    public NaeTimeNodeTuningSettings ChangedFrom(NaeTimeNodeTuningSettings original) => new(NaeTimeNodeLaneTuningSettings.Changed(AdcAttenuation, original.AdcAttenuation));
}
