namespace NaeTime.Hardware.Abstractions;

/// <summary>
/// The clock every time the server records is on: detections, race starts, pack ends and RSSI readings. Hardware clocks are mapped
/// onto it by a <see cref="ClockSynchroniser"/>, so times from different timers, and from before a restart, can be compared.
/// </summary>
public interface IReferenceClock
{
    /// <summary>
    /// The current UTC time. Never goes backwards while the server runs, unless the system clock is stepped by more than a couple
    /// of seconds, and stays within a few milliseconds of the system clock.
    /// </summary>
    DateTime UtcNow { get; }
}
