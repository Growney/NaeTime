namespace NaeTime.Query.Abstractions.Models;

/// <summary>
/// A stretch of a session lane's stored RSSI readings.
/// </summary>
/// <param name="RaceId">The race the readings were kept for; null for the rolling open practice buffer.</param>
/// <param name="ReadingCount">How many readings are stored, across every timer.</param>
public record RssiPeriod(Guid? RaceId, long ReadingCount, DateTime FirstUtcTime, DateTime LastUtcTime);
