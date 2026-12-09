using NaeTime.Command.Abstractions;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Rssi;

internal sealed class RssiQueryHandler(RssiStore store, RssiRecorder recorder) : IRssiQueryHandler
{
    public Task<RssiStorage> GetRssiStorage() => Task.FromResult(new RssiStorage(recorder.PracticeBufferLength, store.GetDatabaseSizeBytes()));

    public Task<IReadOnlyList<RaceRssiSummary>> GetSessionRaceRssi(Guid sessionId) => Task.FromResult(store.GetSessionRaceSummaries(sessionId));

    public Task<IReadOnlyList<RssiValue>> GetRaceRssi(Guid raceId, byte? lane = null) => Task.FromResult(store.GetRaceReadings(raceId, lane));

    public Task<IReadOnlyList<RssiPeriod>> GetSessionLaneRssiPeriods(Guid sessionId, byte lane) => Task.FromResult(store.GetSessionLanePeriods(sessionId, lane));

    public Task<IReadOnlyList<RssiValue>> GetSessionLaneRssi(Guid sessionId, byte lane, DateTime fromUtcTime, DateTime toUtcTime) => Task.FromResult(store.GetSessionLaneReadings(sessionId, lane, fromUtcTime, toUtcTime));

    public Task<LaneDetectionHistory> GetSessionLaneDetection(Guid sessionId, byte lane, DateTime fromUtcTime, DateTime toUtcTime) => Task.FromResult(store.GetSessionLaneDetection(sessionId, lane, fromUtcTime, toUtcTime));
}

internal sealed class RssiCommandHandler(RssiRecorder recorder) : IRssiCommandHandler
{
    public Task DeleteRaceRssi(Guid raceId) => recorder.DeleteRaceAsync(raceId);

    public Task SetRssiPracticeBufferLength(TimeSpan length) => recorder.SetPracticeBufferLengthAsync(length);
}
