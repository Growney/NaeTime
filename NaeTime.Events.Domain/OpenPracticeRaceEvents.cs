namespace NaeTime.Events.Domain;

/// <summary>
/// A lane taking part in an impromptu race, with the pilot flying in it, the video frequency they're on and the lap time limits
/// their race laps are judged by. The limits are fixed for the race: changing the session's or the pilot's practice limits
/// afterwards doesn't change its result. A null limit means none.
/// </summary>
public record OpenPracticeRaceLaneConfiguration(byte Lane, Guid PilotId, byte? BandId, int FrequencyInMHz, TimeSpan? MinimumLapTime = null, TimeSpan? MaximumLapTime = null);

/// <summary>
/// An impromptu (heads up) race was set up in an open practice session. Each pilot races to complete <paramref name="LapCount"/> laps.
/// </summary>
public record OpenPracticeRaceConfigured(Guid SessionId, Guid RaceId, IReadOnlyList<OpenPracticeRaceLaneConfiguration> Lanes, uint LapCount);

/// <summary>
/// The countdown to the race began. The race starts once <paramref name="Countdown"/> has elapsed, at <paramref name="StartSoftwareTime"/> / <paramref name="StartUtcTime"/>.
/// The start is fixed when the countdown begins so the race timing never depends on when the start tone is actually played.
/// </summary>
public record OpenPracticeRaceCountdownStarted(Guid SessionId, Guid RaceId, TimeSpan Countdown, long StartSoftwareTime, DateTime StartUtcTime);

/// <summary>
/// The race finished, either because every pilot completed their laps or because it was ended early.
/// Laps completed after <paramref name="UtcTime"/> don't count towards the race.
/// </summary>
public record OpenPracticeRaceFinished(Guid SessionId, Guid RaceId, DateTime UtcTime);

/// <summary>
/// The race was abandoned without a result.
/// </summary>
public record OpenPracticeRaceCancelled(Guid SessionId, Guid RaceId, DateTime UtcTime);
