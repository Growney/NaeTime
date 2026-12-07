namespace NaeTime.Command.Abstractions;

/// <summary>
/// A lane to use in an impromptu race: the pilot to fly in it, the video frequency it should be tuned to and the lap time
/// limits the pilot's race laps are judged by (null for none).
/// </summary>
public record OpenPracticeRaceLaneSetup(byte Lane, Guid PilotId, byte? BandId, int FrequencyInMHz, TimeSpan? MinimumLapTime = null, TimeSpan? MaximumLapTime = null);
