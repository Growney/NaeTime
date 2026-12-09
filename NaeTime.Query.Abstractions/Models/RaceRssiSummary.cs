namespace NaeTime.Query.Abstractions.Models;

/// <summary>
/// The RSSI readings stored for an impromptu race.
/// </summary>
/// <param name="ReadingCount">How many readings are stored, across every timer and lane in the race.</param>
/// <param name="FirstUtcTime">When the earliest stored reading was taken.</param>
/// <param name="LastUtcTime">When the latest stored reading was taken.</param>
public record RaceRssiSummary(Guid RaceId, long ReadingCount, DateTime FirstUtcTime, DateTime LastUtcTime);
