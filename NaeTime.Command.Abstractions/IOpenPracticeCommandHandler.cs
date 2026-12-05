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

   
    public Task SetMinimumLapTime(Guid sessionId, TimeSpan minimumLapTime);
    public Task ResetMinimumLapTime(Guid sessionId);
    public Task SetMaximumLapTime(Guid sessionId, TimeSpan maximumLapTime);
    public Task ResetMaximumLapTime(Guid sessionId);
    public Task SetPilotMinimumLapTime(Guid sessionId, Guid pilotId, TimeSpan minimumLapTime);
    public Task ResetPilotMinimumLapTime(Guid sessionId, Guid pilotId);
    public Task SetPilotMaximumLapTime(Guid sessionId, Guid pilotId, TimeSpan maximumLapTime);
    public Task ResetPilotMaximumLapTime(Guid sessionId, Guid pilotId);
    public Task MarkEndOfPilotPack(Guid sessionId, Guid pilotId, Guid packEndId, long softwareTime, DateTime utcTime);
    public Task MarkEndOfPilotPackNow(Guid sessionId, Guid pilotId, Guid packEndId);
    public Task RemoveEndOfPilotPack(Guid sessionId, Guid pilotId, Guid packEndId);

}
