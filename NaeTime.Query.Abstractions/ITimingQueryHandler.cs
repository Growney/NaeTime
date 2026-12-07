using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Query.Abstractions;
public interface ITimingQueryHandler
{
    Task<OpenPracticeSession?> GetByIdAsync(Guid id);
    Task<SessionTimingInformation> GetTimingInformation(Guid sessionId, Guid trackId);
    Task<SessionPilotTimingInfo> GetTimingInformation(Guid sessionId, Guid trackId,Guid pilotId);
    Task<Detection?> GetPilotLastDetection(Guid sessionId, Guid trackId, Guid pilotId);
    Task<(TimeSpan? MinimumLapTime, TimeSpan? MaximumLapTime)> GetPilotLapTimeOverrides(Guid sessionId, Guid pilotId);
    /// <summary>
    /// Every pilot in the session with their own lap time limits. Pilots that aren't listed use the session's.
    /// </summary>
    Task<IReadOnlyList<PilotLapTimeOverrides>> GetSessionLapTimeOverrides(Guid sessionId);
    Task<OpenPracticeRace?> GetRace(Guid raceId);
    /// <summary>
    /// The race most recently set up in the session, whatever its status.
    /// </summary>
    Task<OpenPracticeRace?> GetLatestRace(Guid sessionId);
    /// <summary>
    /// Every race set up in the session, whatever its status, in the order they started.
    /// </summary>
    Task<IReadOnlyList<OpenPracticeRace>> GetSessionRaces(Guid sessionId);
}
