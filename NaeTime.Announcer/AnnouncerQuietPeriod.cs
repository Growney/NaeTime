namespace NaeTime.Announcer;

/// <summary>
/// Holds back speech for a while, so announcements don't talk over something that has to be heard, such as a race start countdown.
/// Announcements queued during a quiet period are spoken once it ends (unless they expire first).
/// </summary>
public sealed class AnnouncerQuietPeriod
{
    private static readonly TimeSpan _pollInterval = TimeSpan.FromMilliseconds(50);

    private readonly object _lock = new();
    private DateTime _quietUntilUtc = DateTime.MinValue;

    /// <summary>
    /// Keeps the announcer quiet until <paramref name="untilUtc"/>. Overlapping quiet periods last until the later one ends.
    /// </summary>
    public void HoldUntil(DateTime untilUtc)
    {
        lock (_lock)
        {
            if (untilUtc > _quietUntilUtc)
            {
                _quietUntilUtc = untilUtc;
            }
        }
    }

    public void Release()
    {
        lock (_lock)
        {
            _quietUntilUtc = DateTime.MinValue;
        }
    }

    public bool IsQuiet => DateTime.UtcNow < QuietUntilUtc;

    private DateTime QuietUntilUtc
    {
        get
        {
            lock (_lock)
            {
                return _quietUntilUtc;
            }
        }
    }

    /// <summary>
    /// Completes once the announcer is allowed to speak.
    /// </summary>
    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        while (IsQuiet)
        {
            TimeSpan remaining = QuietUntilUtc - DateTime.UtcNow;
            await Task.Delay(remaining < _pollInterval ? (remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero) : _pollInterval, cancellationToken);
        }
    }
}
