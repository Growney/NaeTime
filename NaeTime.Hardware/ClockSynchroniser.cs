namespace NaeTime.Hardware;

/// <summary>When a hardware clock reading happened, on the reference clock.</summary>
/// <param name="UtcTime">On the reference clock; when it was received if the clock isn't synchronised.</param>
/// <param name="Uncertainty">How far out <paramref name="UtcTime"/> could be; null when the clock isn't synchronised, so <paramref name="UtcTime"/> is when it was received.</param>
/// <param name="ClockEpoch">
/// The run of the hardware clock the reading is from (a new one each time the hardware restarts). Hardware times can only be
/// compared within an epoch. Null when it isn't known which run the reading is from.
/// </param>
public readonly record struct ResolvedTime(DateTime UtcTime, TimeSpan? Uncertainty, uint? ClockEpoch)
{
    public bool IsSynchronised => Uncertainty.HasValue;

    /// <summary>A time from hardware with no clock (or one that can't be used): when it was received.</summary>
    public static ResolvedTime Received(DateTime receivedUtcTime) => new(receivedUtcTime, null, null);
}

/// <param name="ClockEpoch">The run of the hardware clock being synchronised, if known.</param>
/// <param name="IsSynchronised">Hardware times are being mapped onto the reference clock.</param>
/// <param name="IsRoundTrip">Synchronised by asking the hardware for its time (accurate to about half the round trip) rather than from timestamps it sent unasked.</param>
/// <param name="HardwareTimeNow">What the hardware clock reads now (microseconds, usually since it started).</param>
/// <param name="DriftPpm">How fast the hardware clock gains (negative) or loses (positive) on the reference clock, in parts per million.</param>
/// <param name="Uncertainty">How far out a time mapped now could be.</param>
/// <param name="BestRoundTrip">The quickest request/response in the window, less the time the hardware took to respond.</param>
/// <param name="BucketCount">How many 2 second buckets of samples the mapping is fitted to.</param>
/// <param name="EpochChanges">How many times the hardware clock has restarted (or jumped) since the server started.</param>
/// <param name="RejectedRoundTrips">Round trip answers thrown away because they disagreed with the timestamps the hardware sends unasked (see <see cref="ClockSynchroniser.AddRoundTrip"/>).</param>
public sealed record ClockSyncStatus(uint? ClockEpoch, bool IsSynchronised, bool IsRoundTrip, ulong? HardwareTimeNow, double DriftPpm, TimeSpan? Uncertainty, TimeSpan? BestRoundTrip, int BucketCount, DateTime? LastSampleUtcTime, int EpochChanges, int RejectedRoundTrips);

/// <summary>
/// Maps one timer's hardware clock (microseconds) onto the reference clock, so times from different timers (such as the two ends of
/// a split), and times from either side of the timer restarting, can be compared.
/// <para>
/// It is fed samples pairing a hardware time with a reference time. Round trip samples (the server asks for the time and notes
/// when it asked and when the answer came) pin the clock to within half the round trip. One way samples (a timestamp the
/// hardware sent unasked, and when it arrived) only say the hardware time was no later than its arrival, so the lowest offsets are
/// used: the messages that were delayed least. Hardware that can answer round trips should; one way samples are for hardware
/// whose firmware can't be changed. When there are round trip samples one way samples are ignored.
/// </para>
/// <para>
/// Samples go into 2 second buckets keeping only the best of each kind (quickest round trip, lowest one way offset). The mapping is
/// a straight line (offset and drift) fitted to the last 5 minutes of buckets, with outliers dropped.
/// </para>
/// <para>
/// Hardware that reports a boot id (<see cref="SetEpoch"/>) tells us when it restarts. For hardware that doesn't, a restart is
/// spotted by its clock going backwards, or by a run of samples agreeing with each other but not the mapping. After the connection
/// drops (<see cref="ConnectionRestarted"/>) nothing is mapped until a sample shows whether it's the same run of the clock.
/// </para>
/// </summary>
public sealed class ClockSynchroniser
{
    private const long TicksPerMicrosecond = TimeSpan.TicksPerMicrosecond;
    private const ulong BucketMicroseconds = 2_000_000;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    // Crystals are within ±50 ppm; anything well past that is a bad fit, not a real drift.
    private const double MaxDrift = 500e-6;
    // How much a mapping is assumed to wander per second it's carried on past the last sample.
    private const double ExtrapolationDrift = 50e-6;
    private static readonly TimeSpan MinimumDriftSpan = TimeSpan.FromSeconds(20);
    // A one way sample can't say how long the quickest message took to arrive; on a local network it's about this.
    private static readonly TimeSpan OneWayAllowance = TimeSpan.FromMilliseconds(2);
    private static readonly TimeSpan MinimumOutlierLimit = TimeSpan.FromMilliseconds(0.5);
    // Samples this far from the mapping mean the clock jumped (the hardware restarted), unless they're just delayed.
    private static readonly TimeSpan JumpTolerance = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan CandidateAgreement = TimeSpan.FromMilliseconds(50);
    private const int JumpConfirmations = 3;
    // Samples are sent as they're taken, so their clock only goes back if the hardware restarted. Round trips and one way samples are
    // added from different tasks so can be a little out of order; a restart goes back much further than this.
    private const ulong SampleBackwardsToleranceMicroseconds = 1_000_000;
    // A pass is reported after it happens, so later samples may already have arrived; only a big step back is a restart.
    private const ulong ResolveBackwardsToleranceMicroseconds = 10_000_000;
    // A round trip answer this far from the one way samples is from a different clock (see AddRoundTrip).
    private static readonly TimeSpan RoundTripAgreement = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan RoundTripAgreementWindow = TimeSpan.FromSeconds(15);

    private readonly record struct Sample(ulong HardwareTime, long OffsetTicks, long? RoundTripTicks, DateTime UtcTime);

    private sealed class Bucket
    {
        public Sample? BestRoundTrip;
        public Sample? BestOneWay;
        public DateTime LastUtcTime;
    }

    /// <summary>Offset (reference ticks less hardware ticks) at hardware time h is BaseOffsetTicks + A + B × (h − ReferenceHardwareTime).</summary>
    private sealed record Fit(ulong ReferenceHardwareTime, long BaseOffsetTicks, double A, double B, bool IsRoundTrip, TimeSpan BaseUncertainty, TimeSpan? BestRoundTrip, ulong LastHardwareTime, int BucketCount);

    private readonly bool _hasExplicitEpochs;
    private readonly Lock _lock = new();
    private readonly SortedDictionary<ulong, Bucket> _buckets = new();
    private readonly List<Sample> _candidates = new();

    private uint? _epoch;
    private ulong? _lastHardwareTime;
    private DateTime? _lastSampleUtcTime;
    private bool _awaitingVerification;
    private int _epochChanges;
    private int _rejectedRoundTrips;
    private Fit? _fit;
    private bool _fitDirty;

    /// <param name="hasExplicitEpochs">The hardware reports a boot id (passed to <see cref="SetEpoch"/>), so restarts don't need to be guessed.</param>
    public ClockSynchroniser(bool hasExplicitEpochs)
    {
        _hasExplicitEpochs = hasExplicitEpochs;
        if (!hasExplicitEpochs)
        {
            _epoch = NewEpochId();
        }
    }

    public uint? ClockEpoch
    {
        get
        {
            lock (_lock)
            {
                return _epoch;
            }
        }
    }

    /// <summary>The hardware's boot id. A new one means it restarted, so its clock starts again and the mapping is thrown away.</summary>
    public void SetEpoch(uint epoch)
    {
        lock (_lock)
        {
            SetEpochLocked(epoch);
        }
    }

    /// <summary>
    /// The connection to the hardware was lost and made again, so it may have restarted. For hardware without a boot id nothing is
    /// mapped until a sample shows whether the clock carried on.
    /// </summary>
    public void ConnectionRestarted()
    {
        lock (_lock)
        {
            _candidates.Clear();
            if (!_hasExplicitEpochs && _buckets.Count > 0)
            {
                _awaitingVerification = true;
            }
        }
    }

    /// <summary>A timestamp the hardware sent unasked (its clock as it sent the message) and when the message arrived.</summary>
    public void AddOneWay(ulong hardwareTime, DateTime receivedUtcTime)
    {
        lock (_lock)
        {
            AddSample(new Sample(hardwareTime, receivedUtcTime.Ticks - ToTicks(hardwareTime), null, receivedUtcTime));
        }
    }

    /// <summary>
    /// A time request answered by the hardware: when the server sent it and got the answer, and the hardware clock when the request
    /// arrived and when the answer was sent (so the time taken to answer isn't counted as network delay).
    /// <para>
    /// Thrown away if it disagrees with the one way samples near it by more than 50 ms: the hardware answered from a different clock
    /// than the one it stamps its messages with (the LapRF's time record may be), so it can't be used to map that clock.
    /// </para>
    /// </summary>
    public void AddRoundTrip(DateTime requestSentUtcTime, DateTime responseReceivedUtcTime, ulong hardwareReceivedTime, ulong hardwareSentTime)
    {
        if (responseReceivedUtcTime < requestSentUtcTime || hardwareSentTime < hardwareReceivedTime)
        {
            return;
        }

        ulong hardwareMiddle = hardwareReceivedTime + ((hardwareSentTime - hardwareReceivedTime) / 2);
        long elapsedTicks = (responseReceivedUtcTime - requestSentUtcTime).Ticks;
        long referenceMiddleTicks = requestSentUtcTime.Ticks + (elapsedTicks / 2);
        long roundTripTicks = Math.Max(0, elapsedTicks - ToTicks(hardwareSentTime - hardwareReceivedTime));

        lock (_lock)
        {
            Sample sample = new(hardwareMiddle, referenceMiddleTicks - ToTicks(hardwareMiddle), roundTripTicks, responseReceivedUtcTime);
            if (!AgreesWithOneWay(sample))
            {
                _rejectedRoundTrips++;
                return;
            }
            AddSample(sample);
        }
    }

    /// <summary>
    /// When a hardware time (such as a pass) happened on the reference clock. Falls back to when it was received while the clock isn't
    /// synchronised. Never later than when it was received.
    /// </summary>
    /// <param name="epoch">The boot id the hardware sent with the time, for hardware that has one.</param>
    public ResolvedTime Resolve(ulong hardwareTime, DateTime receivedUtcTime, uint? epoch = null)
    {
        lock (_lock)
        {
            if (_hasExplicitEpochs)
            {
                if (epoch.HasValue)
                {
                    SetEpochLocked(epoch.Value);
                }
            }
            else
            {
                if (_awaitingVerification)
                {
                    return ResolvedTime.Received(receivedUtcTime);
                }
                if (_lastHardwareTime is ulong last && hardwareTime + ResolveBackwardsToleranceMicroseconds < last)
                {
                    StartNewEpoch();
                    _lastHardwareTime = hardwareTime;
                    return new ResolvedTime(receivedUtcTime, null, _epoch);
                }
            }

            Fit? fit = GetFit();
            if (fit == null)
            {
                return new ResolvedTime(receivedUtcTime, null, _epoch);
            }

            DateTime mapped = new(ToTicks(hardwareTime) + PredictOffsetTicks(fit, hardwareTime), DateTimeKind.Utc);
            return new ResolvedTime(mapped > receivedUtcTime ? receivedUtcTime : mapped, UncertaintyAt(fit, hardwareTime), _epoch);
        }
    }

    public ClockSyncStatus GetStatus(DateTime utcNow)
    {
        lock (_lock)
        {
            Fit? fit = GetFit();
            bool isSynchronised = fit != null && !_awaitingVerification;
            ulong? hardwareNow = null;
            TimeSpan? uncertainty = null;
            if (fit != null)
            {
                // Inverts the mapping; the drift term is tiny, so one correction is plenty.
                long guess = (utcNow.Ticks - fit.BaseOffsetTicks - (long)Math.Round(fit.A)) / TicksPerMicrosecond;
                long corrected = (utcNow.Ticks - fit.BaseOffsetTicks - (long)Math.Round(fit.A + (fit.B * (guess - (long)fit.ReferenceHardwareTime)))) / TicksPerMicrosecond;
                hardwareNow = corrected < 0 ? 0 : (ulong)corrected;
                uncertainty = UncertaintyAt(fit, hardwareNow.Value);
            }

            return new ClockSyncStatus(_epoch, isSynchronised, fit?.IsRoundTrip ?? false, hardwareNow, (fit?.B ?? 0) / TicksPerMicrosecond * 1e6,
                isSynchronised ? uncertainty : null, fit?.BestRoundTrip, fit?.BucketCount ?? 0, _lastSampleUtcTime, _epochChanges, _rejectedRoundTrips);
        }
    }

    private void SetEpochLocked(uint epoch)
    {
        if (_epoch == epoch)
        {
            return;
        }
        if (_epoch.HasValue)
        {
            _epochChanges++;
        }
        _epoch = epoch;
        Reset();
    }

    private void StartNewEpoch()
    {
        _epoch = NewEpochId();
        _epochChanges++;
        Reset();
    }

    private void Reset()
    {
        _buckets.Clear();
        _candidates.Clear();
        _lastHardwareTime = null;
        _awaitingVerification = false;
        _fit = null;
        _fitDirty = false;
    }

    private void AddSample(Sample sample)
    {
        if (!_hasExplicitEpochs)
        {
            if (_lastHardwareTime is ulong last && sample.HardwareTime + SampleBackwardsToleranceMicroseconds < last)
            {
                StartNewEpoch();
            }
            else if (GetFit() is Fit fit)
            {
                long deviationTicks = sample.OffsetTicks - PredictOffsetTicks(fit, sample.HardwareTime);
                TimeSpan sinceLastSample = _lastSampleUtcTime.HasValue && sample.UtcTime > _lastSampleUtcTime.Value ? sample.UtcTime - _lastSampleUtcTime.Value : TimeSpan.Zero;
                long toleranceTicks = JumpTolerance.Ticks + (long)(sinceLastSample.Ticks * MaxDrift);

                if (Math.Abs(deviationTicks) > toleranceTicks)
                {
                    if (_awaitingVerification)
                    {
                        // Just reconnected and the clock doesn't carry on from before: the hardware restarted.
                        StartNewEpoch();
                    }
                    else
                    {
                        // Could be a delayed message, so only a run of samples agreeing with each other counts as a jump.
                        if (_candidates.Count > 0 && Math.Abs(sample.OffsetTicks - _candidates[^1].OffsetTicks) > CandidateAgreement.Ticks)
                        {
                            _candidates.Clear();
                        }
                        _candidates.Add(sample);
                        if (_candidates.Count < JumpConfirmations)
                        {
                            return;
                        }

                        List<Sample> confirmed = _candidates.ToList();
                        StartNewEpoch();
                        foreach (Sample candidate in confirmed)
                        {
                            Insert(candidate);
                        }
                        return;
                    }
                }
                else
                {
                    _candidates.Clear();
                }
            }

            _awaitingVerification = false;
        }

        Insert(sample);
    }

    /// <summary>
    /// Whether a round trip sample agrees with the lowest one way offset received around the same time (the true offset plus the quickest
    /// delivery). True when there are no one way samples to compare with.
    /// </summary>
    private bool AgreesWithOneWay(Sample roundTrip)
    {
        // Compared by when they arrived, not by hardware time, as a different clock's readings won't be anywhere near.
        long? lowestOneWay = _buckets.Values
            .Select(x => x.BestOneWay)
            .OfType<Sample>()
            .Where(x => (x.UtcTime - roundTrip.UtcTime).Duration() <= RoundTripAgreementWindow)
            .Select(x => (long?)x.OffsetTicks)
            .Min();
        return !lowestOneWay.HasValue || Math.Abs(roundTrip.OffsetTicks - lowestOneWay.Value) <= RoundTripAgreement.Ticks;
    }

    private void Insert(Sample sample)
    {
        if (!_lastHardwareTime.HasValue || sample.HardwareTime > _lastHardwareTime.Value)
        {
            _lastHardwareTime = sample.HardwareTime;
        }
        _lastSampleUtcTime = sample.UtcTime;

        ulong index = sample.HardwareTime / BucketMicroseconds;
        if (!_buckets.TryGetValue(index, out Bucket? bucket))
        {
            _buckets[index] = bucket = new Bucket();
        }

        if (sample.RoundTripTicks.HasValue)
        {
            if (bucket.BestRoundTrip is not Sample best || sample.RoundTripTicks < best.RoundTripTicks)
            {
                bucket.BestRoundTrip = sample;
            }
        }
        else if (bucket.BestOneWay is not Sample best || sample.OffsetTicks < best.OffsetTicks)
        {
            bucket.BestOneWay = sample;
        }

        if (sample.UtcTime > bucket.LastUtcTime)
        {
            bucket.LastUtcTime = sample.UtcTime;
        }

        DateTime windowStart = sample.UtcTime - Window;
        foreach (ulong oldIndex in _buckets.Where(x => x.Value.LastUtcTime < windowStart).Select(x => x.Key).ToList())
        {
            _buckets.Remove(oldIndex);
        }

        _fitDirty = true;
    }

    private Fit? GetFit()
    {
        if (_fitDirty)
        {
            _fit = Calculate();
            _fitDirty = false;
        }
        return _fit;
    }

    private Fit? Calculate()
    {
        bool isRoundTrip = _buckets.Values.Any(x => x.BestRoundTrip.HasValue);
        List<Sample> points = _buckets.Values
            .Select(x => isRoundTrip ? x.BestRoundTrip : x.BestOneWay)
            .OfType<Sample>()
            .ToList();

        if (points.Count == 0)
        {
            return null;
        }

        Sample latest = points[^1];
        double[] xs = points.Select(x => (double)((long)x.HardwareTime - (long)latest.HardwareTime)).ToArray();
        double[] ys = points.Select(x => (double)(x.OffsetTicks - latest.OffsetTicks)).ToArray();
        bool[] kept = Enumerable.Repeat(true, points.Count).ToArray();

        (double a, double b) = LeastSquares(xs, ys, kept);

        // Drop samples well off the line (delayed messages that were still the best in their bucket), then fit again.
        double[] residuals = xs.Select((x, i) => ys[i] - (a + (b * x))).ToArray();
        double median = Median(residuals);
        double mad = Median(residuals.Select(x => Math.Abs(x - median)).ToArray());
        double limit = Math.Max(3 * 1.4826 * mad, MinimumOutlierLimit.Ticks);
        for (int i = 0; i < residuals.Length; i++)
        {
            kept[i] = Math.Abs(residuals[i] - median) <= limit;
        }
        if (kept.Any(x => x))
        {
            (a, b) = LeastSquares(xs, ys, kept);
        }

        double rms = Math.Sqrt(xs.Select((x, i) => (x, i)).Where(p => kept[p.i]).Select(p => Math.Pow(ys[p.i] - (a + (b * p.x)), 2)).DefaultIfEmpty(0).Average());

        List<long> roundTrips = points.Where((_, i) => kept[i]).Select(x => x.RoundTripTicks).OfType<long>().Order().ToList();
        TimeSpan sampleUncertainty = isRoundTrip && roundTrips.Count > 0 ? TimeSpan.FromTicks(roundTrips[roundTrips.Count / 2] / 2) : OneWayAllowance;
        TimeSpan? bestRoundTrip = roundTrips.Count > 0 ? TimeSpan.FromTicks(roundTrips[0]) : null;

        return new Fit(latest.HardwareTime, latest.OffsetTicks, a, b, isRoundTrip, TimeSpan.FromTicks((long)rms) + sampleUncertainty, bestRoundTrip, latest.HardwareTime, points.Count);
    }

    private static (double A, double B) LeastSquares(double[] xs, double[] ys, bool[] kept)
    {
        int n = 0;
        double sumX = 0, sumY = 0;
        for (int i = 0; i < xs.Length; i++)
        {
            if (kept[i])
            {
                n++;
                sumX += xs[i];
                sumY += ys[i];
            }
        }
        double meanX = sumX / n;
        double meanY = sumY / n;

        double minX = xs.Where((_, i) => kept[i]).Min();
        double maxX = xs.Where((_, i) => kept[i]).Max();
        if (n < 3 || maxX - minX < MinimumDriftSpan.TotalMicroseconds)
        {
            return (meanY, 0);
        }

        double sxx = 0, sxy = 0;
        for (int i = 0; i < xs.Length; i++)
        {
            if (kept[i])
            {
                sxx += (xs[i] - meanX) * (xs[i] - meanX);
                sxy += (xs[i] - meanX) * (ys[i] - meanY);
            }
        }
        double b = sxy / sxx;
        // B is offset ticks per hardware microsecond, so the drift is B / TicksPerMicrosecond.
        if (double.IsNaN(b) || Math.Abs(b) > MaxDrift * TicksPerMicrosecond)
        {
            return (meanY, 0);
        }
        return (meanY - (b * meanX), b);
    }

    private static double Median(double[] values)
    {
        double[] sorted = values.Order().ToArray();
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    private static long PredictOffsetTicks(Fit fit, ulong hardwareTime)
        => fit.BaseOffsetTicks + (long)Math.Round(fit.A + (fit.B * ((long)hardwareTime - (long)fit.ReferenceHardwareTime)));

    private static TimeSpan UncertaintyAt(Fit fit, ulong hardwareTime)
    {
        ulong beyond = hardwareTime > fit.LastHardwareTime ? hardwareTime - fit.LastHardwareTime : 0;
        return fit.BaseUncertainty + TimeSpan.FromTicks((long)(ToTicks(beyond) * ExtrapolationDrift));
    }

    private static long ToTicks(ulong microseconds) => (long)microseconds * TicksPerMicrosecond;

    private static uint NewEpochId() => (uint)Random.Shared.NextInt64(1, uint.MaxValue);
}
