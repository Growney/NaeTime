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
}
