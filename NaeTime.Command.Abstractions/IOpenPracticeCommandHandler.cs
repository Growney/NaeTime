namespace NaeTime.Command.Abstractions;
public interface IOpenPracticeCommandHandler
{
    public Task ScheduleSession(Guid id, Guid trackId, string name, TimeSpan? minimumLapTime, TimeSpan? maximumLapTime);
    public Task CloneSession(Guid newId, Guid existingId, string newName);
    public Task CloneSessionOnNewTrack(Guid newId, Guid existingId, string newName, Guid trackId);
    public Task RenameSession(Guid sessionId, string name);
    public Task DisableLane(Guid sessionId, byte lane);
    public Task EnableLane(Guid sessionId, byte lane);
    public Task TuneLane(Guid sessionId, byte lane, byte? bandId, int frequencyInMhz);
    public Task SetLanePilot(Guid sessionId, byte lane, Guid pilotId);
    public Task ResetLanePilot(Guid sessionId, byte lane);
    /// <summary>
    /// Swaps the pilots in <paramref name="fromLane"/> and <paramref name="toLane"/>. If <paramref name="toLane"/> is empty the pilot is moved across.
    /// </summary>
    public Task SwapLanePilot(Guid sessionId, byte fromLane, byte toLane);
    /// <summary>Adds a pilot to the session without putting them on a lane, so they're attending it. Nothing changes if they already are.</summary>
    public Task AddPilot(Guid sessionId, Guid pilotId);
    /// <summary>Takes a pilot out of the session. Refused while they're on a lane, or once they have timing in it.</summary>
    public Task RemovePilot(Guid sessionId, Guid pilotId);

   
    public Task SetMinimumLapTime(Guid sessionId, TimeSpan minimumLapTime);
    public Task ResetMinimumLapTime(Guid sessionId);
    public Task SetMaximumLapTime(Guid sessionId, TimeSpan maximumLapTime);
    public Task ResetMaximumLapTime(Guid sessionId);
    public Task SetPilotMinimumLapTime(Guid sessionId, Guid pilotId, TimeSpan minimumLapTime);
    public Task ResetPilotMinimumLapTime(Guid sessionId, Guid pilotId);
    public Task SetPilotMaximumLapTime(Guid sessionId, Guid pilotId, TimeSpan maximumLapTime);
    public Task ResetPilotMaximumLapTime(Guid sessionId, Guid pilotId);
    public Task MarkEndOfPilotPack(Guid sessionId, Guid pilotId, Guid packEndId, DateTime utcTime);
    public Task MarkEndOfPilotPackNow(Guid sessionId, Guid pilotId, Guid packEndId);
    public Task RemoveEndOfPilotPack(Guid sessionId, Guid pilotId, Guid packEndId);

    /// <summary>
    /// Sets up an impromptu race in the session and starts counting down to its start. Each lane is tuned and assigned its pilot as part of the setup.
    /// </summary>
    public Task StartRace(Guid sessionId, Guid raceId, IEnumerable<OpenPracticeRaceLaneSetup> lanes, uint lapCount, TimeSpan countdown);
    /// <summary>
    /// Ends the race now with the result as it stands. Ending a race that is still counting down cancels it.
    /// </summary>
    public Task FinishRace(Guid sessionId, Guid raceId);
    /// <summary>
    /// Abandons the race without a result.
    /// </summary>
    public Task CancelRace(Guid sessionId, Guid raceId);
    /// <summary>
    /// Adds a pass of the lap gate the timer missed, <paramref name="raceTime"/> after the race started, for a pilot in the race.
    /// </summary>
    public Task AddRacePass(Guid sessionId, Guid raceId, Guid pilotId, Guid detectionId, TimeSpan raceTime);
    /// <summary>
    /// Adds a detection the timer missed in one of the session's lanes, at a time in the past, for the pilot that was flying in
    /// the lane then. Used to correct timing after reviewing the lane's RSSI.
    /// </summary>
    /// <param name="hardwareTime">
    /// The timer's own clock (microseconds) at the detection, when it was placed against that clock, so its laps are timed against
    /// the timer's other detections on it; otherwise null.
    /// </param>
    /// <param name="clockEpoch">The run of the timer's clock <paramref name="hardwareTime"/> is from, as given by the RSSI readings it was placed against.</param>
    /// <remarks>Refused during a race the lane was in: those detections are added with <see cref="AddRaceLaneDetection"/>.</remarks>
    public Task AddLaneDetection(Guid sessionId, byte lane, Guid timerId, Guid pilotId, Guid detectionId, DateTime utcTime, ulong? hardwareTime = null, uint? clockEpoch = null);
    /// <summary>
    /// Adds a detection the timer missed in one of a race's lanes, on any of the track's timers, for the pilot racing in the lane.
    /// The time must be from the race's start to when it finished (or now, while it's running).
    /// </summary>
    /// <param name="hardwareTime">As for <see cref="AddLaneDetection"/>, as is <paramref name="clockEpoch"/>.</param>
    public Task AddRaceLaneDetection(Guid sessionId, Guid raceId, byte lane, Guid timerId, Guid detectionId, DateTime utcTime, ulong? hardwareTime = null, uint? clockEpoch = null);

}
