namespace NaeTime.Client.BlazorWebApp.Client.Components.Charts;

/// <summary>A plotted point. <see cref="Tooltip"/> lines are shown on hover.</summary>
public record ChartPoint(double X, double Y, IReadOnlyList<string> Tooltip, bool Emphasis = false);

/// <summary>A line series. Each segment is drawn as its own unbroken line (e.g. one per run).</summary>
public record LineSeries(string Name, string Colour, IReadOnlyList<IReadOnlyList<ChartPoint>> Segments, bool Dashed = false, bool ShowPoints = true);

public record ChartReferenceLine(double Y, string Label);

public record BarItem(string Key, string Label, double Value, string ValueLabel, string Colour, string? Tooltip = null, string? Href = null);

public record BoxPlotItem(string Key, string Label, string Colour, double WhiskerLow, double LowerQuartile, double Median, double UpperQuartile, double WhiskerHigh, double Best, string Tooltip, string? Href = null);

public static class ChartScale
{
    /// <summary>Round tick values covering [min, max] (inclusive where possible).</summary>
    public static IReadOnlyList<double> NiceTicks(double min, double max, int targetCount, double minimumStep = 0)
    {
        if (max <= min)
        {
            return new[] { min };
        }
        double step = NiceNumber((max - min) / Math.Max(1, targetCount - 1));
        if (step < minimumStep)
        {
            step = minimumStep;
        }
        List<double> ticks = new();
        double start = Math.Ceiling(min / step) * step;
        for (double v = start; v <= max + step * 1e-9; v += step)
        {
            ticks.Add(Math.Round(v / step) * step);
        }
        return ticks;
    }

    private static double NiceNumber(double range)
    {
        double exponent = Math.Floor(Math.Log10(range));
        double fraction = range / Math.Pow(10, exponent);
        double nice = fraction < 1.5 ? 1 : fraction < 3 ? 2 : fraction < 7 ? 5 : 10;
        return nice * Math.Pow(10, exponent);
    }
}

public static class TimeTicks
{
    private static readonly double[] Steps = [15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200];

    /// <summary>Clock-friendly ticks (seconds) for an axis measured in seconds.</summary>
    public static IReadOnlyList<double> Generate(double min, double max, int targetCount)
    {
        if (max <= min)
        {
            return new[] { min };
        }
        double raw = (max - min) / Math.Max(1, targetCount - 1);
        double step = Steps.FirstOrDefault(x => x >= raw, Steps[^1]);
        List<double> ticks = new();
        for (double v = Math.Ceiling(min / step) * step; v <= max; v += step)
        {
            ticks.Add(v);
        }
        return ticks;
    }
}

/// <summary>One segment of a <see cref="SplitBar"/>: a split's time and how it ranks (purple/green/orange).</summary>
public record SplitBarSegment(byte Number, TimeSpan? Duration, NaeTime.Client.BlazorWebApp.Client.Statistics.TimingRank Rank, string? Tooltip = null);
