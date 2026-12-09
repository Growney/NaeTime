using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Components.Hardware;

/// <summary>The clock RSSI readings and detections are placed by when reviewing them.</summary>
public enum RssiClock
{
    /// <summary>
    /// The timer's own clock (microseconds since it started), stamped when the reading was taken or the pass detected. Exact
    /// between the timer's own readings and passes, and a detection added here gets the timer's clock, so its laps are timed on it.
    /// </summary>
    Hardware,
    /// <summary>
    /// The server's reference clock, which every timer's clock is synchronised to: when the reading was taken or the pass happened.
    /// Timers whose clock couldn't be synchronised are placed by when their readings reached the server.
    /// </summary>
    Synchronised,
}

/// <summary>
/// Places a lane's RSSI readings and detections on the review charts' time axis by a chosen <see cref="RssiClock"/>.
/// <para>
/// The charts share one axis, in milliseconds since the Unix epoch, so they scroll together and race bounds (kept on the reference
/// clock) can be shown on them. Synchronised, a time is placed at itself. By hardware, each run of a timer's clock (its clock epoch:
/// a new one every time the timer restarts) is a segment lined up with the reference clock by its readings' median offset, so
/// within a chart everything is spaced exactly by the timer's clock.
/// </para>
/// </summary>
public sealed class RssiTimeline
{
    // How far past a segment's readings a point can be and still be placed by it.
    private const double SegmentMarginMs = 5_000;

    /// <summary>
    /// A run of a timer's clock (<paramref name="ClockEpoch"/>). A clock time <c>c</c> (ms) in it is placed at <c>c + OffsetMs</c> on the chart.
    /// </summary>
    public sealed record ClockSegment(uint ClockEpoch, double StartChartMs, double EndChartMs, double OffsetMs);

    public static readonly RssiTimeline Empty = new([], RssiClock.Synchronised);

    private readonly Dictionary<Guid, List<ClockSegment>> _segments = new();

    public RssiClock Clock { get; }

    private readonly List<RssiValue> _readings;
    private readonly List<double> _readingTimes;

    /// <summary>The readings, in time order (as given, then as appended).</summary>
    public IReadOnlyList<RssiValue> Readings => _readings;

    /// <summary>Where each of <see cref="Readings"/> is placed on the chart, by index.</summary>
    public IReadOnlyList<double> ReadingTimes => _readingTimes;

    public RssiTimeline(IReadOnlyList<RssiValue> readings, RssiClock clock)
    {
        Clock = clock;
        _readings = readings.ToList();

        foreach (IGrouping<Guid, RssiValue> timer in readings.GroupBy(x => x.TimerId))
        {
            _segments[timer.Key] = timer
                .Where(x => x.HardwareTime.HasValue && x.ClockEpoch.HasValue)
                .GroupBy(x => x.ClockEpoch!.Value)
                .Select(BuildSegment)
                .ToList();
        }

        _readingTimes = new List<double>(_readings.Count);
        foreach (RssiValue reading in _readings)
        {
            _readingTimes.Add(Place(reading.TimerId, reading.HardwareTime, reading.ClockEpoch, reading.UtcTime));
        }
    }

    /// <summary>
    /// Where something a timer stamped (a reading, its detection levels or a peak) is placed on its chart: by its hardware time
    /// when reviewing by hardware and its run of the clock is known, otherwise by its reference clock time.
    /// </summary>
    public double Place(Guid timerId, ulong? hardwareTime, uint? clockEpoch, DateTime utcTime)
        => Clock == RssiClock.Hardware && hardwareTime.HasValue && FindByEpoch(timerId, clockEpoch) is ClockSegment segment
            ? hardwareTime.Value / 1000.0 + segment.OffsetMs
            : ToMs(utcTime);

    /// <summary>
    /// Adds a reading that has just arrived, after the others. A run of a timer's clock not seen before is lined up by this first
    /// reading; one already known is stretched to cover it.
    /// </summary>
    /// <returns>Where the reading is placed on the chart.</returns>
    public double Append(RssiValue reading)
    {
        if (reading.HardwareTime.HasValue && reading.ClockEpoch.HasValue)
        {
            if (!_segments.TryGetValue(reading.TimerId, out List<ClockSegment>? segments))
            {
                _segments[reading.TimerId] = segments = new();
            }
            double hardwareMs = reading.HardwareTime.Value / 1000.0;
            int index = segments.FindIndex(x => x.ClockEpoch == reading.ClockEpoch.Value);
            if (index < 0)
            {
                double offset = ToMs(reading.UtcTime) - hardwareMs;
                segments.Add(new ClockSegment(reading.ClockEpoch.Value, hardwareMs + offset, hardwareMs + offset, offset));
            }
            else
            {
                ClockSegment segment = segments[index];
                double chartMs = hardwareMs + segment.OffsetMs;
                segments[index] = segment with { StartChartMs = Math.Min(segment.StartChartMs, chartMs), EndChartMs = Math.Max(segment.EndChartMs, chartMs) };
            }
        }

        double time = Place(reading.TimerId, reading.HardwareTime, reading.ClockEpoch, reading.UtcTime);
        _readings.Add(reading);
        _readingTimes.Add(time);
        return time;
    }

    /// <summary>Drops the readings taken before <paramref name="utcTime"/>, such as ones that have fallen out of a rolling buffer.</summary>
    public void RemoveBefore(DateTime utcTime)
    {
        int count = 0;
        while (count < _readings.Count && _readings[count].UtcTime < utcTime)
        {
            count++;
        }
        if (count > 0)
        {
            _readings.RemoveRange(0, count);
            _readingTimes.RemoveRange(0, count);
        }
    }

    /// <summary>The segments of the timer's clock, for labelling its axis; empty when synchronised.</summary>
    public IReadOnlyList<ClockSegment> GetSegments(Guid timerId) => Clock == RssiClock.Hardware ? _segments.GetValueOrDefault(timerId) ?? [] : [];

    /// <summary>
    /// Where the detection is placed on its timer's chart. It's estimated when it isn't placed by the chosen clock: by hardware, a
    /// detection without a hardware time (or from a run of the clock with no readings); synchronised, a timer's pass whose clock
    /// wasn't synchronised (it's when the pass reached the server).
    /// </summary>
    public (double ChartMs, bool IsEstimated) GetDetectionTime(Detection detection)
    {
        double utcMs = ToMs(detection.UtcTime);
        if (Clock == RssiClock.Synchronised)
        {
            return (utcMs, detection.HardwareTime.HasValue && !detection.TimeUncertainty.HasValue);
        }
        if (detection.TimerId.HasValue && detection.HardwareTime.HasValue && FindByEpoch(detection.TimerId.Value, detection.ClockEpoch) is ClockSegment segment)
        {
            return (detection.HardwareTime.Value / 1000.0 + segment.OffsetMs, false);
        }
        return (utcMs, true);
    }

    /// <summary>The reference clock time for a point on the charts. Exact when synchronised; by hardware, as near as the timer's clock lines up.</summary>
    public DateTime GetUtcTime(double chartMs) => FromMs(chartMs);

    /// <summary>
    /// The timer's clock (microseconds) and the run of it at a point on its chart, when placed by hardware time; otherwise null, so
    /// a detection placed synchronised isn't tied to the timer's clock.
    /// </summary>
    public (ulong HardwareTime, uint ClockEpoch)? GetHardwareTime(Guid timerId, double chartMs)
    {
        if (Clock != RssiClock.Hardware || FindByChart(timerId, chartMs) is not ClockSegment segment)
        {
            return null;
        }
        double hardwareMs = chartMs - segment.OffsetMs;
        return hardwareMs < 0 ? null : ((ulong)Math.Round(hardwareMs * 1000), segment.ClockEpoch);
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
        RssiClock.Hardware when GetHardwareTime(timerId, chartMs) is (ulong hardware, _) => $"hardware {FormatClock(hardware / 1000.0)}",
        RssiClock.Synchronised => GetUtcTime(chartMs).ToLocalTime().ToString("HH:mm:ss.fff"),
        _ => $"≈ {GetUtcTime(chartMs).ToLocalTime():HH:mm:ss.fff}",
    };

    /// <summary>A detection's times on each clock, and how well they're synchronised, to compare them.</summary>
    public static string DescribeDetectionTimes(Detection detection)
    {
        string synchronisation = detection.TimeUncertainty is TimeSpan uncertainty
            ? $" ±{uncertainty.TotalMilliseconds:0.0} ms"
            : detection.HardwareTime.HasValue ? " (not synchronised: when it reached the server)" : string.Empty;
        string hardware = detection.HardwareTime.HasValue ? FormatClock(detection.HardwareTime.Value / 1000.0) : "none";
        return $"{detection.UtcTime.ToLocalTime():HH:mm:ss.fff}{synchronisation} · hardware {hardware}";
    }

    /// <summary>
    /// Lines a run of the timer's clock up with the reference clock: the median gap between the reading times, which for a
    /// synchronised clock is its offset, and for one that isn't is about the time readings took to reach the server.
    /// </summary>
    private static ClockSegment BuildSegment(IGrouping<uint, RssiValue> epoch)
    {
        List<double> gaps = epoch.Select(x => ToMs(x.UtcTime) - x.HardwareTime!.Value / 1000.0).Order().ToList();
        double offset = gaps[gaps.Count / 2];
        return new ClockSegment(
            epoch.Key,
            epoch.Min(x => x.HardwareTime!.Value) / 1000.0 + offset,
            epoch.Max(x => x.HardwareTime!.Value) / 1000.0 + offset,
            offset);
    }

    private ClockSegment? FindByEpoch(Guid timerId, uint? clockEpoch)
        => clockEpoch.HasValue && _segments.TryGetValue(timerId, out List<ClockSegment>? segments) ? segments.FirstOrDefault(x => x.ClockEpoch == clockEpoch.Value) : null;

    // The segment nearest the point on the chart, if it's close enough to be trusted.
    private ClockSegment? FindByChart(Guid timerId, double chartMs)
    {
        if (!_segments.TryGetValue(timerId, out List<ClockSegment>? segments) || segments.Count == 0)
        {
            return null;
        }
        double Distance(ClockSegment x) => chartMs < x.StartChartMs ? x.StartChartMs - chartMs : chartMs > x.EndChartMs ? chartMs - x.EndChartMs : 0;
        ClockSegment nearest = segments.MinBy(Distance)!;
        return Distance(nearest) <= SegmentMarginMs ? nearest : null;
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
