using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Query.Abstractions.Projections;
public interface IOpenPracticeProjection
{
    OpenPracticeSession? GetSession(Guid sessionId);
    (TimeSpan? MinimumLapTime, TimeSpan? MaximumLapTime) GetPilotLapTimeOverrides(Guid sessionId, Guid pilotId);
    /// <summary>Every pilot in the session with their own lap time limits.</summary>
    IReadOnlyList<PilotLapTimeOverrides> GetSessionLapTimeOverrides(Guid sessionId);
}
