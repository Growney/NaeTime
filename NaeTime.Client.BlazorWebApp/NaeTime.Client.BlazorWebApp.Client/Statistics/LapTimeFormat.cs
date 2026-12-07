using System.Globalization;

namespace NaeTime.Client.BlazorWebApp.Client.Statistics;

public static class LapTimeFormat
{
    /// <summary>12.345 under a minute, 1:02.345 above. Null / zero renders as a dash.</summary>
    public static string Format(TimeSpan? value)
    {
        if (value == null || value.Value <= TimeSpan.Zero)
        {
            return "–";
        }
        TimeSpan v = value.Value;
        if (v.TotalMinutes >= 1)
        {
            return $"{(int)v.TotalMinutes}:{v.Seconds:00}.{v.Milliseconds:000}";
        }
        return v.TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture);
    }

    public static string FormatSeconds(double seconds) => Format(TimeSpan.FromSeconds(seconds));

    /// <summary>Signed delta, e.g. +0.123 / -1.204.</summary>
    public static string FormatDelta(TimeSpan delta)
    {
        string sign = delta < TimeSpan.Zero ? "-" : "+";
        TimeSpan abs = delta.Duration();
        string body = abs.TotalMinutes >= 1
            ? $"{(int)abs.TotalMinutes}:{abs.Seconds:00}.{abs.Milliseconds:000}"
            : abs.TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture);
        return sign + body;
    }

    /// <summary>Human duration, e.g. 4m 12s / 1h 03m.</summary>
    public static string FormatDuration(TimeSpan value)
    {
        if (value.TotalHours >= 1)
        {
            return $"{(int)value.TotalHours}h {value.Minutes:00}m";
        }
        if (value.TotalMinutes >= 1)
        {
            return $"{(int)value.TotalMinutes}m {value.Seconds:00}s";
        }
        return $"{value.TotalSeconds:0}s";
    }

    public static string Ordinal(int value)
    {
        int mod100 = value % 100;
        string suffix = (mod100 is >= 11 and <= 13) ? "th" : (value % 10) switch
        {
            1 => "st",
            2 => "nd",
            3 => "rd",
            _ => "th",
        };
        return value + suffix;
    }
}
