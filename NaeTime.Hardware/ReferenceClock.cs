using NaeTime.Hardware.Abstractions;
using System.Diagnostics;

namespace NaeTime.Hardware;

/// <summary>
/// UTC carried forward by the stopwatch, so it never jumps when the system clock is corrected, and steered gently towards the
/// system clock so it stays absolute and comparable across restarts.
/// <para>
/// The steering is limited to <see cref="MaxSlewRate"/>, so a duration measured on this clock is out by at most that fraction of
/// itself, even while the system clock is being corrected. A system clock more than <see cref="StepThreshold"/> out was set by hand
/// or was badly wrong, so the clock steps to it rather than spend hours catching up, and the rest of the app (which uses the
/// system clock) agrees with it.
/// </para>
/// </summary>
public sealed class ReferenceClock : IReferenceClock
{
    // 1 ms per second: much faster than a PC's crystal drifts from the NTP corrected time, small enough not to matter to a lap.
    private const double MaxSlewRate = 0.001;
    private static readonly TimeSpan StepThreshold = TimeSpan.FromSeconds(2);

    private readonly Lock _lock = new();
    private bool _started;
    private long _lastTimestamp;
    private DateTime _last;

    public DateTime UtcNow
    {
        get
        {
            lock (_lock)
            {
                long timestamp = Stopwatch.GetTimestamp();
                DateTime system = DateTime.UtcNow;

                if (!_started)
                {
                    _started = true;
                    _lastTimestamp = timestamp;
                    _last = system;
                    return system;
                }

                TimeSpan elapsed = Stopwatch.GetElapsedTime(_lastTimestamp, timestamp);
                DateTime carried = _last + elapsed;
                TimeSpan error = system - carried;

                DateTime now;
                if (error.Duration() > StepThreshold)
                {
                    now = system;
                }
                else
                {
                    long maxAdjustTicks = (long)(elapsed.Ticks * MaxSlewRate);
                    now = carried + TimeSpan.FromTicks(Math.Clamp(error.Ticks, -maxAdjustTicks, maxAdjustTicks));
                }

                _lastTimestamp = timestamp;
                _last = now;
                return now;
            }
        }
    }
}
