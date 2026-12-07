using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Query.Abstractions.Projections;
public interface ITimingProjection
{
    SessionPilotTimingInfo GetSessionPilotTimingInfo(Guid sessionId, Guid trackId, Guid pilotId);
    SessionTimingInformation GetSessionTimingInfo(Guid sessionId, Guid trackId);
    /// <summary>
    /// The pilots that have timing (detections) in the given session on the given track.
    /// </summary>
    IEnumerable<Guid> GetSessionPilots(Guid sessionId, Guid trackId);
    /// <summary>
    /// The pilot's most recent lap gate detection; detections from split detectors are ignored.
    /// </summary>
    Detection? GetLastPilotDetection(Guid sessionId, Guid trackId, Guid pilotId);
    Detection? GetDetection(Guid detectionId);
    OpenPracticeRace? GetRace(Guid raceId);
    /// <summary>
    /// The race most recently set up in the session, whatever its status.
    /// </summary>
    OpenPracticeRace? GetLatestRace(Guid sessionId);
    /// <summary>
    /// Every race set up in the session, whatever its status, in the order they started.
    /// </summary>
    IReadOnlyList<OpenPracticeRace> GetSessionRaces(Guid sessionId);
}