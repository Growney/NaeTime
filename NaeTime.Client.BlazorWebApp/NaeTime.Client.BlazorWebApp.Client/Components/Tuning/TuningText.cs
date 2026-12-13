using System.Globalization;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Components.Tuning;

/// <summary>Where a lane tuner saves changes in the active tuning profile.</summary>
public enum TuningSaveTarget
{
    /// <summary>The timer lane's override.</summary>
    Lane,
    /// <summary>The override of the pilot flying the lane.</summary>
    Pilot,
    /// <summary>The profile's defaults for that type of timer.</summary>
    ProfileDefault,
}

/// <summary>How tuning is described on screen.</summary>
public static class TuningText
{
    // Higher attenuation widens the ADC input range so a strong RSSI signal doesn't saturate, at the cost of resolution
    public static readonly (byte Value, string Label)[] AdcAttenuations =
    [
        (0, "0 dB (~0-0.95 V)"),
        (1, "2.5 dB (~0-1.25 V)"),
        (2, "6 dB (~0-1.75 V)"),
        (3, "11 dB (~0-3 V)"),
    ];

    public static string AdcAttenuation(byte? attenuation)
        => attenuation is null ? "-" : AdcAttenuations.FirstOrDefault(x => x.Value == attenuation).Label ?? attenuation.Value.ToString(CultureInfo.CurrentCulture);

    public static string Mode(bool? isAutomatic) => isAutomatic switch
    {
        true => "automatic",
        false => "manual",
        null => "-",
    };

    /// <summary>Where a value comes from, for the lane a tuner shows.</summary>
    public static string Source(TuningSource source) => source switch
    {
        TuningSource.Pilot => "pilot",
        TuningSource.Timer => "lane",
        TuningSource.ProfileDefault => "profile default",
        _ => "built-in",
    };

    public static string PilotName(Pilot? pilot)
    {
        if (pilot is null)
        {
            return "Unknown pilot";
        }
        if (!string.IsNullOrWhiteSpace(pilot.Callsign))
        {
            return pilot.Callsign;
        }
        string name = $"{pilot.Firstname} {pilot.Lastname}".Trim();
        return string.IsNullOrEmpty(name) ? "Unnamed pilot" : name;
    }

    /// <summary>The values set, e.g. "Entry 55%, Min peak 7000", or "Nothing set".</summary>
    public static string Describe(NaeTimeNodeLaneTuningSettings? tuning)
    {
        if (tuning is null)
        {
            return "Nothing set";
        }
        List<string> parts = [];
        Add(parts, tuning.IsAutomatic, x => x ? "Automatic" : "Manual");
        Add(parts, tuning.EntryPercent, x => $"Entry {x}%");
        Add(parts, tuning.ExitPercent, x => $"Exit {x}%");
        Add(parts, tuning.AcceptPercent, x => $"Accept {x}%");
        Add(parts, tuning.MinimumPeakHeight, x => $"Min peak {x}");
        Add(parts, tuning.EntryThreshold, x => $"Entry threshold {x}");
        Add(parts, tuning.ExitThreshold, x => $"Exit threshold {x}");
        Add(parts, tuning.TimingPercent, x => $"Timing {x}%");
        Add(parts, tuning.MergeMilliseconds, x => $"Merge {x} ms");
        Add(parts, tuning.PoweredMargin, x => $"Powered margin {x}");
        Add(parts, tuning.FlyingMovement, x => $"Flying movement {x}");
        return Join(parts);
    }

    public static string Describe(ImmersionRCLapRFLaneTuningSettings? tuning)
    {
        if (tuning is null)
        {
            return "Nothing set";
        }
        List<string> parts = [];
        Add(parts, tuning.Gain, x => $"Gain {x}");
        Add(parts, tuning.Threshold, x => $"Threshold {x.ToString(CultureInfo.CurrentCulture)}");
        return Join(parts);
    }

    public static string Describe(FPVGateLaneTuningSettings? tuning)
    {
        if (tuning is null)
        {
            return "Nothing set";
        }
        List<string> parts = [];
        Add(parts, tuning.EntryThreshold, x => $"Enter At {x}");
        Add(parts, tuning.ExitThreshold, x => $"Exit At {x}");
        return Join(parts);
    }

    public static string Describe(NaeTimeNodeTuningSettings? tuning)
    {
        if (tuning is null)
        {
            return "Nothing set";
        }
        List<string> parts = [];
        Add(parts, tuning.AdcAttenuation, x => $"Attenuation {AdcAttenuation(x)}");
        return Join(parts);
    }

    private static void Add<T>(List<string> parts, T? value, Func<T, string> describe) where T : struct
    {
        if (value.HasValue)
        {
            parts.Add(describe(value.Value));
        }
    }

    private static string Join(List<string> parts) => parts.Count == 0 ? "Nothing set" : string.Join(", ", parts);
}
