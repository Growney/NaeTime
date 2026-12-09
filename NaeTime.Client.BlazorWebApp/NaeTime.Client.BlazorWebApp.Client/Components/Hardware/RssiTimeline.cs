using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Components.Hardware;

/// <summary>The clock RSSI readings and detections are placed by when reviewing them.</summary>
public enum RssiClock
{
    /// <summary>
    /// The timer's own clock (microseconds since it started), stamped when the reading was taken or the pass detected. The most
    /// accurate, as it isn't delayed by getting the reading to the server, but each timer has its own.
    /// </summary>
    Hardware,
    /// <summary>The server's software timer (milliseconds since it started), stamped when the reading or pass reached the server.</summary>
    Software,
    /// <summary>The server's clock when the reading or pass reached the server.</summary>
    Utc,
}

/// <summary>
/// Places a lane's RSSI readings and detections on the review charts' time axis by a chosen <see cref="RssiClock"/>.
/// <para>
/// The charts share one axis, in milliseconds since the Unix epoch, so they scroll together and race bounds (kept in UTC) can be
/// shown on them. By UTC, a time is placed at itself. By another clock, each timer's clock is lined up with UTC by an offset worked
/// out from that timer's readings, so within a chart everything is spaced exactly by that clock. The offset is the smallest gap
/// between a reading being taken and reaching the server (UTC minus the clock, low percentile so the odd outlier doesn't count),
/// so a hardware time lands at about when it really happened.
/// </para>
/// <para>
/// A clock restarts when a timer is power cycled (hardware) or the server restarts (software), so each timer's readings are split
/// into segments wherever its clock jumps, each lined up on its own.
/// </para>
/// </summary>
public sealed class RssiTimeline
{
    // A jump of this much between the clock and UTC from one reading to the next means the clock restarted.
    private const double ClockJumpMs = 30_000;
    // How far past a segment's readings a detection can be and still be placed by it.
    private const double SegmentMarginMs = 5_000;
    private const double OffsetPercentile = 0.01;

    /// <summary>
    /// A stretch of a timer's clock with no restart. A clock time <c>c</c> in it is placed at <c>c + OffsetMs</c> on the chart.
    /// </summary>
    public sealed record ClockSegment(double StartChartMs, double EndChartMs, double OffsetMs, double StartUtcMs, double EndUtcMs);

    public static readonly RssiTimeline Empty = new([], RssiClock.Utc);

    private readonly Dictionary<Guid, List<ClockSegment>> _hardwareSegments = new();
    private readonly Dictionary<Guid, List<ClockSegment>> _softwareSegments = new();

    public RssiClock Clock { get; }

    /// <summary>The readings, in the order given (time order).</summary>
    public IReadOnlyList<RssiValue> Readings { get; }

    /// <summary>Where each of <see cref="Readings"/> is placed on the chart, by index.</summary>
    public IReadOnlyList<double> ReadingTimes { get; }

    public RssiTimeline(IReadOnlyList<RssiValue> readings, RssiClock clock)
    {
        Clock = clock;
        Readings = readings;

        double[] times = new double[readings.Count];
        Dictionary<Guid, List<int>> byTimer = new();
        for (int i = 0; i < readings.Count; i++)
        {
            if (!byTimer.TryGetValue(readings[i].TimerId, out List<int>? indexes))
            {
                byTimer[readings[i].TimerId] = indexes = new();
            }
            indexes.Add(i);
        }

        foreach ((Guid timerId, List<int> indexes) in byTimer)
        {
            // Software time first, as it's what readings without a hardware time fall back to.
            (List<ClockSegment> software, double[] softwareTimes) = BuildSegments(indexes.Select(i => ((double?)readings[i].SoftwareTime, ToMs(readings[i].UtcTime))).ToList());
            (List<ClockSegment> hardware, double[] hardwareTimes) = BuildSegments(indexes.Select(i => (readings[i].HardwareTime.HasValue ? readings[i].HardwareTime!.Value / 1000.0 : (double?)null, ToMs(readings[i].UtcTime))).ToList());
            _softwareSegments[timerId] = software;
            _hardwareSegments[timerId] = hardware;

            for (int n = 0; n < indexes.Count; n++)
            {
                int i = indexes[n];
                times[i] = clock switch
                {
                    RssiClock.Hardware => !double.IsNaN(hardwareTimes[n]) ? hardwareTimes[n] : softwareTimes[n],
                    RssiClock.Software => softwareTimes[n],
                    _ => ToMs(readings[i].UtcTime),
                };
            }
        }
        ReadingTimes = times;
    }

    /// <summary>The segments of the timer's chosen clock, for labelling its axis; empty when placed by UTC.</summary>
    public IReadOnlyList<ClockSegment> GetSegments(Guid timerId) => Clock switch
    {
        RssiClock.Hardware => _hardwareSegments.GetValueOrDefault(timerId) ?? [],
        RssiClock.Software => _softwareSegments.GetValueOrDefault(timerId) ?? [],
        _ => [],
    };

    /// <summary>
    /// Where the detection is placed on its timer's chart. It's estimated (placed by another clock) when it doesn't have a time on
    /// the chosen clock, such as a manual detection with no hardware time, or there are no readings to line its timer's clock up with.
    /// </summary>
    public (double ChartMs, bool IsEstimated) GetDetectionTime(Detection detection)
    {
        double utcMs = ToMs(detection.UtcTime);
        if (Clock == RssiClock.Utc || !detection.TimerId.HasValue)
        {
            return (utcMs, Clock != RssiClock.Utc);
        }
        Guid timerId = detection.TimerId.Value;
        if (Clock == RssiClock.Hardware && detection.HardwareTime.HasValue && FindByUtc(_hardwareSegments, timerId, utcMs) is ClockSegment hardware)
        {
            return (detection.HardwareTime.Value / 1000.0 + hardware.OffsetMs, false);
        }
        if (FindByUtc(_softwareSegments, timerId, utcMs) is ClockSegment software)
        {
            return (detection.SoftwareTime + software.OffsetMs, Clock == RssiClock.Hardware);
        }
        return (utcMs, true);
    }

    /// <summary>The UTC time for a point on the charts. Exact when placed by UTC; otherwise as near as the clocks line up.</summary>
    public DateTime GetUtcTime(double chartMs) => FromMs(chartMs);

    /// <summary>The server's software timer at a point on the timer's chart; null if it has no readings to work it out from.</summary>
    public long? GetSoftwareTime(Guid timerId, double chartMs)
    {
        // By UTC or hardware the chart is lined up with UTC, as the software segments are, so either way it's the chart time less the offset.
        ClockSegment? segment = Clock == RssiClock.Software ? FindByChart(_softwareSegments, timerId, chartMs) : FindByUtc(_softwareSegments, timerId, chartMs);
        return segment == null ? null : (long)Math.Round(chartMs - segment.OffsetMs);
    }

    /// <summary>
    /// The timer's hardware clock (microseconds) at a point on its chart, when placed by hardware time; otherwise null, as a point
    /// placed by when readings reached the server can't say exactly when the timer saw it.
    /// </summary>
    public ulong? GetHardwareTime(Guid timerId, double chartMs)
    {
        if (Clock != RssiClock.Hardware || FindByChart(_hardwareSegments, timerId, chartMs) is not ClockSegment segment)
        {
            return null;
        }
        double hardwareMs = chartMs - segment.OffsetMs;
        return hardwareMs < 0 ? null : (ulong)Math.Round(hardwareMs * 1000);
    }

    /// <summary>
    /// Where on the timer's chart its strongest reading is within <paramref name="windowMs"/> of <paramref name="chartMs"/> (where
    /// the pilot passed closest to the timer), out of the readings <paramref name="include"/> allows; null when there are none.
    /// </summary>
    public double? FindPeak(Guid timerId, double chartMs, double windowMs, Func<double, bool>? include = null)
    {
        double? peakTime = null;
        float peakRssi = float.MinValue;
        for (int i = 0; i < Readings.Count; i++)
        {
            double time = ReadingTimes[i];
            if (Readings[i].TimerId == timerId && Math.Abs(time - chartMs) <= windowMs && Readings[i].Rssi > peakRssi && (include == null || include(time)))
            {
                peakTime = time;
                peakRssi = Readings[i].Rssi;
            }
        }
        return peakTime;
    }

    /// <summary>A point on the timer's chart, as the clock being reviewed reads it.</summary>
    public string DescribeChartTime(Guid timerId, double chartMs) => Clock switch
    {
        RssiClock.Hardware when GetHardwareTime(timerId, chartMs) is ulong hardware => $"hardware {FormatClock(hardware / 1000.0)}",
        RssiClock.Software when GetSoftwareTime(timerId, chartMs) is long software => $"software {FormatClock(software)}",
        RssiClock.Utc => GetUtcTime(chartMs).ToLocalTime().ToString("HH:mm:ss.fff"),
        _ => $"≈ {GetUtcTime(chartMs).ToLocalTime():HH:mm:ss.fff}",
    };

    /// <summary>A detection's times on each clock, to compare them.</summary>
    public static string DescribeDetectionTimes(Detection detection)
        => $"UTC {detection.UtcTime.ToLocalTime():HH:mm:ss.fff} · software {FormatClock(detection.SoftwareTime)} · hardware {(detection.HardwareTime.HasValue ? FormatClock(detection.HardwareTime.Value / 1000.0) : "none")}";

    /// <summary>
    /// Splits a timer's points (clock time, UTC; null clock times are skipped) wherever the clock jumps, and lines each segment up
    /// with UTC. Returns where each point lands on the chart (NaN for those without a clock time).
    /// </summary>
    private static (List<ClockSegment> Segments, double[] ChartTimes) BuildSegments(IReadOnlyList<(double? ClockMs, double UtcMs)> points)
    {
        List<ClockSegment> segments = new();
        double[] chartTimes = Enumerable.Repeat(double.NaN, points.Count).ToArray();
        List<int> current = new();

        void Close()
        {
            if (current.Count == 0)
            {
                return;
            }
            List<double> gaps = current.Select(i => points[i].UtcMs - points[i].ClockMs!.Value).Order().ToList();
            double offset = gaps[(int)Math.Floor((gaps.Count - 1) * OffsetPercentile)];
            foreach (int i in current)
            {
                chartTimes[i] = points[i].ClockMs!.Value + offset;
            }
            segments.Add(new ClockSegment(
                current.Min(i => points[i].ClockMs!.Value) + offset,
                current.Max(i => points[i].ClockMs!.Value) + offset,
                offset,
                current.Min(i => points[i].UtcMs),
                current.Max(i => points[i].UtcMs)));
            current.Clear();
        }

        for (int i = 0; i < points.Count; i++)
        {
            if (!points[i].ClockMs.HasValue)
            {
                continue;
            }
            if (current.Count > 0)
            {
                (double? lastClock, double lastUtc) = points[current[^1]];
                double clockStep = points[i].ClockMs!.Value - lastClock!.Value;
                double utcStep = points[i].UtcMs - lastUtc;
                if (clockStep < -1 || Math.Abs(clockStep - utcStep) > ClockJumpMs)
                {
                    Close();
                }
            }
            current.Add(i);
        }
        Close();
        return (segments, chartTimes);
    }

    private static ClockSegment? FindByUtc(Dictionary<Guid, List<ClockSegment>> segments, Guid timerId, double utcMs)
        => Nearest(segments, timerId, x => utcMs < x.StartUtcMs ? x.StartUtcMs - utcMs : utcMs > x.EndUtcMs ? utcMs - x.EndUtcMs : 0);

    private static ClockSegment? FindByChart(Dictionary<Guid, List<ClockSegment>> segments, Guid timerId, double chartMs)
        => Nearest(segments, timerId, x => chartMs < x.StartChartMs ? x.StartChartMs - chartMs : chartMs > x.EndChartMs ? chartMs - x.EndChartMs : 0);

    // The segment nearest the time, if it's close enough to be trusted.
    private static ClockSegment? Nearest(Dictionary<Guid, List<ClockSegment>> segments, Guid timerId, Func<ClockSegment, double> distance)
    {
        if (!segments.TryGetValue(timerId, out List<ClockSegment>? timerSegments) || timerSegments.Count == 0)
        {
            return null;
        }
        ClockSegment nearest = timerSegments.MinBy(distance)!;
        return distance(nearest) <= SegmentMarginMs ? nearest : null;
    }

    public static double ToMs(DateTime utcTime)
        => (DateTime.SpecifyKind(utcTime.Kind == DateTimeKind.Local ? utcTime.ToUniversalTime() : utcTime, DateTimeKind.Utc) - DateTime.UnixEpoch).TotalMilliseconds;

    public static DateTime FromMs(double ms) => DateTime.UnixEpoch.AddMilliseconds(ms);

    /// <summary>A clock reading (milliseconds since the clock started) as h:mm:ss.fff, as the charts label it.</summary>
    public static string FormatClock(double ms)
    {
        TimeSpan time = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}.{time.Milliseconds:000}";
    }
}
