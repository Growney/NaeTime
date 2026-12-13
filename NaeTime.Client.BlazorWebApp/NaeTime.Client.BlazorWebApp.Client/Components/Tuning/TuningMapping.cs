using NaeTime.Command.Abstractions;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Components.Tuning;

/// <summary>Tuning read from a profile, as the commands that set it take it.</summary>
public static class TuningMapping
{
    public static NodeLaneTuning ToCommand(this NaeTimeNodeLaneTuningSettings tuning)
        => new(tuning.IsAutomatic, tuning.EntryPercent, tuning.ExitPercent, tuning.AcceptPercent, tuning.TimingPercent, tuning.MinimumPeakHeight,
            tuning.PoweredMargin, tuning.FlyingMovement, tuning.MergeMilliseconds, tuning.EntryThreshold, tuning.ExitThreshold);

    public static LapRFLaneTuning ToCommand(this ImmersionRCLapRFLaneTuningSettings tuning) => new(tuning.Gain, tuning.Threshold);

    public static NodeTuning ToCommand(this NaeTimeNodeTuningSettings tuning) => new(tuning.AdcAttenuation);

    public static GateLaneTuning ToCommand(this FPVGateLaneTuningSettings tuning) => new(tuning.EntryThreshold, tuning.ExitThreshold);
}
