namespace NaeTime.Command.Abstractions;

/// <summary>
/// Manages the RSSI readings kept for review.
/// </summary>
public interface IRssiCommandHandler
{
    /// <summary>
    /// Deletes every RSSI reading stored for the race. If the race is still running its lanes stop being recorded for it.
    /// </summary>
    Task DeleteRaceRssi(Guid raceId);

    /// <summary>
    /// Sets how long open practice readings (those not part of a race) are kept for. Shortening it deletes the older readings
    /// straight away. Must be between <c>RssiStorage.MinimumPracticeBufferLength</c> and <c>RssiStorage.MaximumPracticeBufferLength</c>.
    /// </summary>
    Task SetRssiPracticeBufferLength(TimeSpan length);
}
