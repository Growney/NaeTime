using NaeTime.Events.Integration.Models;
using NaeTime.Query.Abstractions.Models;
using SessionType = NaeTime.Events.Integration.Models.SessionType;

namespace NaeTime.Events.Integration;

/// <summary>
/// A lane in a race with everything needed to call it out.
/// </summary>
/// <param name="PilotName">The pilot's callsign, falling back to their first then last name.</param>
/// <param name="FrequencyName">The channel name (e.g. R1), or null for a custom frequency.</param>
public record RaceLaneDetails(byte Lane, Guid PilotId, string? PilotName, int FrequencyInMHz, string? FrequencyName);

/// <summary>
/// The countdown to a race began. The race starts at <paramref name="StartUtcTime"/>.
/// </summary>
public record RaceCountdownStarted(Guid SessionId, SessionType SessionType, Guid TrackId, Guid RaceId, uint LapCount, DateTime StartUtcTime, IReadOnlyList<RaceLaneDetails> Lanes);

/// <summary>
/// The race's start time was reached.
/// </summary>
public record RaceStarted(Guid SessionId, SessionType SessionType, Guid TrackId, Guid RaceId);

/// <summary>
/// A pilot passed the lap gate for the first time since the race started.
/// </summary>
public record RaceHoleshot(Guid SessionId, SessionType SessionType, Guid RaceId, Guid DetectionId, Guid PilotId, string? PilotName);

/// <summary>
/// A pilot completed a lap of the race. They're done once <paramref name="LapNumber"/> reaches <paramref name="LapCount"/>.
/// <paramref name="LapNumber"/> only counts valid passes, so it goes back down when a detection is invalidated.
/// </summary>
public record RaceLapCompleted(Guid SessionId, SessionType SessionType, Guid RaceId, Guid DetectionId, Guid PilotId, string? PilotName, uint LapNumber, uint LapCount, TimeSpan Duration)
{
    /// <summary>The lap that completed the pilot's race.</summary>
    public bool IsFinishingLap => LapNumber == LapCount;
    /// <summary>A lap counted after the pilot had already completed the race's laps. Often a sign an earlier detection was false.</summary>
    public bool IsExtraLap => LapNumber > LapCount;
    /// <summary>How many laps the pilot has counted past the race's lap count, including this one.</summary>
    public uint ExtraLaps => LapNumber > LapCount ? LapNumber - LapCount : 0;
    public uint LapsRemaining => LapNumber >= LapCount ? 0 : LapCount - LapNumber;
}

/// <summary>
/// A marshal invalidated (or restored) one of a pilot's lap gate passes while the race was running, changing the laps they've completed.
/// </summary>
/// <param name="LapsCompleted">The pilot's race laps completed once the change is taken into account, up to the race's lap count.</param>
public record RaceDetectionValidityChanged(Guid SessionId, SessionType SessionType, Guid RaceId, Guid DetectionId, Guid PilotId, string? PilotName, bool IsValid, uint LapsCompleted, uint LapCount)
{
    public uint LapsRemaining => LapsCompleted >= LapCount ? 0 : LapCount - LapsCompleted;
}

/// <summary>
/// A pilot in the running race went down before completing the race's laps: they went longer than their race maximum lap time
/// without a counted pass (crashed or landed), or the marshal ended their pack.
/// </summary>
public record RacePilotDown(Guid SessionId, SessionType SessionType, Guid RaceId, Guid PilotId, string? PilotName, uint LapsCompleted, uint LapCount);

/// <summary>
/// A down pilot in the running race is back in the air: they passed the gate again while other pilots were still racing (or a
/// marshal's correction put them back in the race).
/// </summary>
public record RacePilotRecovered(Guid SessionId, SessionType SessionType, Guid RaceId, Guid PilotId, string? PilotName, uint LapsCompleted, uint LapCount);

/// <summary>
/// No pilot in the running race is in the air: every pilot has completed the race's laps or is down, so the race is over and down
/// pilots can no longer recover. The race is still running until the marshal has reviewed and completed it. Published again if a
/// correction puts a pilot back in the race and the race is then done again.
/// </summary>
/// <param name="AllFinished">Every pilot completed the race's laps; none are down.</param>
public record RaceAllPilotsDone(Guid SessionId, SessionType SessionType, Guid RaceId, bool AllFinished);

/// <summary>
/// A pilot's result in a finished race.
/// </summary>
/// <param name="Position">1 for the winner. Pilots that didn't finish are still placed, behind every finisher.</param>
/// <param name="RaceTime">Time from the race start to the pilot's final lap; null when they didn't finish.</param>
public record RaceResult(int Position, Guid PilotId, string? PilotName, uint LapsCompleted, bool Finished, TimeSpan? RaceTime);

/// <summary>
/// The race finished, with the pilots' <paramref name="Results"/> in finishing order.
/// </summary>
public record RaceFinished(Guid SessionId, SessionType SessionType, Guid RaceId, uint LapCount, IReadOnlyList<RaceResult> Results);

/// <summary>
/// The race was abandoned without a result.
/// </summary>
public record RaceCancelled(Guid SessionId, SessionType SessionType, Guid RaceId);

/// <summary>
/// A race was set up, or its progress or result changed: its countdown started, a pilot's passes changed, or it finished or was cancelled.
/// Carries the race as it is now.
/// </summary>
public record RaceChanged(Guid SessionId, SessionType SessionType, OpenPracticeRace Race);
