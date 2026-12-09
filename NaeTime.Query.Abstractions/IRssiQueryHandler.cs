using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Query.Abstractions;

/// <summary>
/// Reads the RSSI readings kept for review. Readings are only kept from the lanes in use: every reading from an impromptu race's
/// lanes (until deleted), and a rolling buffer of each open practice session (see <see cref="GetRssiStorage"/>). Readings reach
/// storage in batches, so the last couple of seconds may not be there yet.
/// </summary>
public interface IRssiQueryHandler
{
    /// <summary>
    /// How long open practice readings are kept for, and how much space the stored readings take up.
    /// </summary>
    Task<RssiStorage> GetRssiStorage();

    /// <summary>
    /// The races in the session that have RSSI readings stored, whatever their status.
    /// </summary>
    Task<IReadOnlyList<RaceRssiSummary>> GetSessionRaceRssi(Guid sessionId);

    /// <summary>
    /// The RSSI readings stored for the race, in the order they were taken. Pass <paramref name="lane"/> to read just that lane.
    /// </summary>
    Task<IReadOnlyList<RssiValue>> GetRaceRssi(Guid raceId, byte? lane = null);

    /// <summary>
    /// The periods of the session that have RSSI readings stored for the lane: one for each race, and one for the rolling open
    /// practice buffer. Periods can overlap, such as a race flown in the last few minutes while the lane wasn't racing.
    /// </summary>
    Task<IReadOnlyList<RssiPeriod>> GetSessionLaneRssiPeriods(Guid sessionId, byte lane);

    /// <summary>
    /// Every RSSI reading stored for the session's lane, from any of its timers, taken from <paramref name="fromUtcTime"/> to
    /// <paramref name="toUtcTime"/>, in the order they were taken.
    /// </summary>
    Task<IReadOnlyList<RssiValue>> GetSessionLaneRssi(Guid sessionId, byte lane, DateTime fromUtcTime, DateTime toUtcTime);

    /// <summary>
    /// The pass detection levels and peaks (passes and rejected peaks) stored for the session's lane, from any of its timers that
    /// report them, from <paramref name="fromUtcTime"/> to <paramref name="toUtcTime"/>. Kept alongside the readings, the same way.
    /// </summary>
    Task<LaneDetectionHistory> GetSessionLaneDetection(Guid sessionId, byte lane, DateTime fromUtcTime, DateTime toUtcTime);
}
