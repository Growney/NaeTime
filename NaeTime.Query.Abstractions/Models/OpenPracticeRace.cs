namespace NaeTime.Query.Abstractions.Models;

public enum OpenPracticeRaceStatus
{
    CountingDown,
    Running,
    Finished,
    Cancelled,
}

/// <summary>
/// The moment an impromptu race started. For the pilots in the race it breaks their timing, like the end of a pack,
/// so the lap they were on when the race started isn't joined to their race laps.
/// </summary>
public record OpenPracticeRaceStart(Guid RaceId, Guid SessionId, long SoftwareTime, DateTime UtcTime) : ITimingOccasion;

/// <summary>
/// A lap of the race, timed from lap gate pass to lap gate pass. The first lap starts at the pilot's whole shot (their first pass of the lap gate after the start).
/// </summary>
public record OpenPracticeRaceLap(uint LapNumber, Detection StartDetection, Detection EndDetection, TimeSpan Duration);

public enum OpenPracticeRacePassType
{
    /// <summary>The first counted pass after the start.</summary>
    Holeshot,
    /// <summary>A pass that completed one of the race's laps.</summary>
    Lap,
    /// <summary>A counted pass after the pilot had already completed the race's laps. Often a sign an earlier detection was false.</summary>
    ExtraLap,
    /// <summary>A detection marked invalid, so not counted.</summary>
    Invalid,
    /// <summary>A detection too soon after the previous pass (under the pilot's race minimum lap time), so not counted.</summary>
    TooShort,
    /// <summary>
    /// A pass after the race was done (no pilot was in the air) by a pilot who was down then. Held rather than counted until the
    /// marshal marks the detection valid, after which it counts like any other pass. Invalidating it excludes it.
    /// </summary>
    Held,
}

/// <summary>
/// A pass of the lap gate during a race, whether or not it counted.
/// </summary>
/// <param name="LapNumber">The lap this pass completed, counting on past the race's laps for extra laps; null for passes that didn't complete a lap.</param>
/// <param name="LapTime">Time since the previous counted pass, for passes that completed a lap.</param>
/// <param name="RaceTime">Time from the race start to this pass.</param>
/// <param name="IsAfterRaceDone">
/// The pass came after the race was done from a pilot who was down then: it's <see cref="OpenPracticeRacePassType.Held"/> unless the
/// marshal marked it valid.
/// </param>
public record OpenPracticeRacePass(Detection Detection, OpenPracticeRacePassType Type, uint? LapNumber, TimeSpan? LapTime, TimeSpan RaceTime, bool IsAfterRaceDone = false);

/// <summary>
/// A time a race pilot was down: from going longer than their race maximum lap time without a counted pass (or having their pack
/// ended) until the pass that put them back in the air; open ended while they're still down.
/// </summary>
public record OpenPracticeRaceDownPeriod(DateTime StartUtcTime, DateTime? EndUtcTime)
{
    public bool Covers(DateTime utcTime) => StartUtcTime <= utcTime && (!EndUtcTime.HasValue || utcTime < EndUtcTime.Value);
}

/// <summary>
/// A pilot's progress through a race.
/// </summary>
/// <param name="Holeshot">The pilot's first pass of the lap gate after the race started.</param>
/// <param name="Laps">The race's laps, up to the race's lap count.</param>
/// <param name="ExtraLaps">Laps counted after the pilot completed the race's laps, numbered on from the last race lap.</param>
/// <param name="Passes">Every pass of the lap gate during the race, counted or not, in time order. Used to review and correct the race.</param>
/// <param name="RaceTime">Time from the race start to the pilot completing their final lap; null until they have.</param>
/// <param name="MinimumLapTime">The shortest lap allowed in this race; null for no limit.</param>
/// <param name="MaximumLapTime">
/// The longest the pilot can go without a counted pass in this race (from the start to their whole shot, then from pass to pass)
/// before they're down; null for no limit. A pilot that crashes or lands then doesn't hold the race up. It never stops a lap counting.
/// </param>
/// <param name="DownPeriods">Each time the pilot was down during the race, in time order.</param>
/// <param name="DownUtcTime">
/// When the pilot went down, if they're down as of when the race was read: they timed out, or the marshal ended their pack. A pilot
/// that timed out is back in the air if they pass the gate again before the race is done. Null while they're in the air.
/// </param>
/// <param name="TimeoutUtcTime">
/// While the race is running and the pilot is in the air, when they'll go down without another counted pass; null when there's no
/// maximum lap time. Lets a client see the pilot go down without reloading the race.
/// </param>
public record OpenPracticeRacePilot(byte Lane, Guid PilotId, byte? BandId, int FrequencyInMHz, Detection? Holeshot, IReadOnlyList<OpenPracticeRaceLap> Laps, IReadOnlyList<OpenPracticeRaceLap> ExtraLaps, IReadOnlyList<OpenPracticeRacePass> Passes, bool IsFinished, TimeSpan? RaceTime, TimeSpan? MinimumLapTime, TimeSpan? MaximumLapTime, IReadOnlyList<OpenPracticeRaceDownPeriod> DownPeriods, DateTime? DownUtcTime, DateTime? TimeoutUtcTime)
{
    public int LapsCompleted => Laps.Count;
    public DateTime? LastPassUtcTime => Laps.Count > 0 ? Laps[^1].EndDetection.UtcTime : Holeshot?.UtcTime;

    /// <summary>The pilot hasn't finished and is down (crashed, landed or had their pack ended), as of when the race was read.</summary>
    public bool IsDown => !IsFinished && DownUtcTime.HasValue;

    /// <summary>Whether the pilot is down at <paramref name="utcNow"/> (server time), counting a time out since the race was read.</summary>
    public bool IsDownAt(DateTime utcNow) => !IsFinished && (DownUtcTime.HasValue || TimeoutUtcTime <= utcNow);

    /// <summary>The pilot isn't in the air at <paramref name="utcNow"/> (server time): they finished or are down.</summary>
    public bool IsDoneAt(DateTime utcNow) => IsFinished || IsDownAt(utcNow);
}

/// <summary>
/// An impromptu race run during an open practice session.
/// </summary>
/// <param name="EndUtcTime">When the race finished or was cancelled; null while it is counting down or running.</param>
/// <param name="AsOfUtcTime">The server time the race was read at, so a client whose clock differs can still count down to the start accurately.</param>
/// <param name="LapGateTimerId">The timer at the track's lap gate, which race passes are added to; null when the track has no timers.</param>
/// <param name="DoneUtcTime">
/// When the race was done: the first moment no pilot was in the air (every pilot had finished or was down). Passes after it from
/// pilots who were down then are held for the marshal to include. Null while any pilot is still racing.
/// </param>
public record OpenPracticeRace(Guid RaceId, Guid SessionId, uint LapCount, TimeSpan Countdown, DateTime StartUtcTime, long StartSoftwareTime, DateTime? EndUtcTime, OpenPracticeRaceStatus Status, IReadOnlyList<OpenPracticeRacePilot> Pilots, DateTime AsOfUtcTime, Guid? LapGateTimerId, DateTime? DoneUtcTime)
{
    public bool IsInProgress => Status is OpenPracticeRaceStatus.CountingDown or OpenPracticeRaceStatus.Running;

    /// <summary>
    /// Whether detections in <paramref name="lane"/> at <paramref name="utcTime"/> belong to this race rather than to open practice:
    /// the lane is racing, and the time is from the start until the race finished (open ended while it's still going). A cancelled
    /// race never owns detections, as its laps are timed as practice.
    /// </summary>
    public bool OwnsDetection(byte lane, DateTime utcTime)
        => Status != OpenPracticeRaceStatus.Cancelled
        && Pilots.Any(x => x.Lane == lane)
        && utcTime >= StartUtcTime
        && (!EndUtcTime.HasValue || utcTime <= EndUtcTime.Value);
    public bool AllPilotsFinished => Pilots.Count > 0 && Pilots.All(x => x.IsFinished);
    /// <summary>No pilot is in the air (every pilot has finished or is down), as of when the race was read, so the race can be completed.</summary>
    public bool AllPilotsDone => DoneUtcTime.HasValue;
    /// <summary>No pilot is in the air at <paramref name="utcNow"/> (server time), counting time outs since the race was read.</summary>
    public bool AreAllPilotsDoneAt(DateTime utcNow) => DoneUtcTime.HasValue || (Pilots.Count > 0 && Pilots.All(x => x.IsDoneAt(utcNow)));

    /// <summary>
    /// The pilots in race order: those that finished by race time, then the rest by laps completed and who got there first.
    /// </summary>
    public IReadOnlyList<OpenPracticeRacePilot> GetStandings() => Pilots
        .OrderByDescending(x => x.IsFinished)
        .ThenBy(x => x.RaceTime ?? TimeSpan.MaxValue)
        .ThenByDescending(x => x.LapsCompleted)
        .ThenByDescending(x => x.Holeshot != null)
        .ThenBy(x => x.LastPassUtcTime ?? DateTime.MaxValue)
        .ThenBy(x => x.Lane)
        .ToList();
}
