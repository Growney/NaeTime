using EventDbLite.Abstractions;
using EventDbLite.Exceptions;
using NaeTime.Command.Abstractions;
using NaeTime.Command.Aggregates;
using NaeTime.Hardware;
using NaeTime.Hardware.Abstractions;
using NaeTime.Query.Abstractions;
using System.ComponentModel.DataAnnotations;
using System.Numerics;
using System.Xml.Linq;

namespace NaeTime.Command;

public class OpenPracticeCommandHandler : IOpenPracticeCommandHandler
{
    private readonly IAggregateRepository _repository;
    private readonly ITrackQueryHandler _trackQueryHandler;
    private readonly IReferenceClock _clock;
    private readonly ITimingQueryHandler _timingQueryHandler;
    public OpenPracticeCommandHandler(IAggregateRepository repository, ITrackQueryHandler trackQueryHandler, IReferenceClock clock, ITimingQueryHandler timingQueryHandler)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _trackQueryHandler = trackQueryHandler ?? throw new ArgumentNullException(nameof(trackQueryHandler));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _timingQueryHandler = timingQueryHandler ?? throw new ArgumentNullException(nameof(timingQueryHandler));
    }

    public Task StartRace(Guid sessionId, Guid raceId, IEnumerable<OpenPracticeRaceLaneSetup> lanes, uint lapCount, TimeSpan countdown) => ConcurrencyException.Retry(async () =>
    {
        Query.Abstractions.Models.OpenPracticeSession session = await _timingQueryHandler.GetByIdAsync(sessionId).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
        if (!session.IsActive)
        {
            // Detections are only recorded against the active session so a race anywhere else could never be timed.
            throw new InvalidOperationException("A race can only be run in the active session.");
        }

        List<Events.Domain.OpenPracticeRaceLaneConfiguration> raceLanes = lanes.Select(x => new Events.Domain.OpenPracticeRaceLaneConfiguration(x.Lane, x.PilotId, x.BandId, x.FrequencyInMHz, x.MinimumLapTime, x.MaximumLapTime)).ToList();
        byte? missingLane = raceLanes.Select(x => (byte?)x.Lane).FirstOrDefault(lane => !session.Lanes.Any(sessionLane => sessionLane.Lane == lane));
        if (missingLane.HasValue)
        {
            throw new ArgumentException($"Lane {missingLane} does not exist in session {sessionId}.", nameof(lanes));
        }

        OpenPracticeSessionRacing racing = await _repository.Get<OpenPracticeSessionRacing, Guid>(sessionId).ConfigureAwait(false)
            ?? _repository.CreateNew(() => new OpenPracticeSessionRacing(sessionId));
        racing.StartRace(raceId, raceLanes, lapCount, countdown, _clock.UtcNow);
        await _repository.Save<OpenPracticeSessionRacing, Guid>(racing).ConfigureAwait(false);
    });

    public Task FinishRace(Guid sessionId, Guid raceId) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticeSessionRacing racing = await _repository.Get<OpenPracticeSessionRacing, Guid>(sessionId).ConfigureAwait(false) ?? throw new ArgumentException($"Session {sessionId} has no races.", nameof(sessionId));
        racing.FinishRace(raceId, _clock.UtcNow);
        await _repository.Save<OpenPracticeSessionRacing, Guid>(racing).ConfigureAwait(false);
    });

    public async Task AddLaneDetection(Guid sessionId, byte lane, Guid timerId, Guid pilotId, Guid detectionId, DateTime utcTime, ulong? hardwareTime = null, uint? clockEpoch = null)
    {
        Query.Abstractions.Models.OpenPracticeSession session = await _timingQueryHandler.GetByIdAsync(sessionId).ConfigureAwait(false) ?? throw new ArgumentException($"Session {sessionId} does not exist.", nameof(sessionId));
        if (!session.Lanes.Any(x => x.Lane == lane))
        {
            throw new ArgumentException($"Lane {lane} does not exist in session {sessionId}.", nameof(lane));
        }
        Query.Abstractions.Models.Track? track = await _trackQueryHandler.GetTrack(session.TrackId).ConfigureAwait(false);
        if (track is null || !track.Detectors.Any(x => x.Id == timerId))
        {
            throw new ValidationException("The timer isn't on the session's track.");
        }
        utcTime = utcTime.Kind == DateTimeKind.Local ? utcTime.ToUniversalTime() : DateTime.SpecifyKind(utcTime, DateTimeKind.Utc);
        if (utcTime > _clock.UtcNow)
        {
            throw new ValidationException("A detection can't be in the future.");
        }
        IReadOnlyList<Query.Abstractions.Models.OpenPracticeRace> races = await _timingQueryHandler.GetSessionRaces(sessionId).ConfigureAwait(false);
        if (races.Any(x => x.OwnsDetection(lane, utcTime)))
        {
            throw new ValidationException("That time is during a race this lane was in, so correct it from the race's review.");
        }

        // Pinned to the session and pilot, as a manual detection would otherwise go to whoever is in the lane now.
        Detection detection = _repository.CreateNew(() => new Detection(detectionId, timerId, lane, utcTime, hardwareTime, clockEpoch));
        detection.OverrideSession(sessionId);
        detection.OverridePilot(pilotId);
        detection.SetStatus(true);
        await _repository.Save<Detection, Guid>(detection).ConfigureAwait(false);
    }

    public async Task AddRaceLaneDetection(Guid sessionId, Guid raceId, byte lane, Guid timerId, Guid detectionId, DateTime utcTime, ulong? hardwareTime = null, uint? clockEpoch = null)
    {
        Query.Abstractions.Models.OpenPracticeRace race = await _timingQueryHandler.GetRace(raceId).ConfigureAwait(false) ?? throw new ArgumentException($"Race {raceId} does not exist.", nameof(raceId));
        if (race.SessionId != sessionId)
        {
            throw new ArgumentException($"Race {raceId} is not in session {sessionId}.", nameof(raceId));
        }
        Query.Abstractions.Models.OpenPracticeRacePilot racer = race.Pilots.FirstOrDefault(x => x.Lane == lane) ?? throw new ArgumentException($"Lane {lane} isn't in the race.", nameof(lane));
        Query.Abstractions.Models.OpenPracticeSession session = await _timingQueryHandler.GetByIdAsync(sessionId).ConfigureAwait(false) ?? throw new ArgumentException($"Session {sessionId} does not exist.", nameof(sessionId));
        Query.Abstractions.Models.Track? track = await _trackQueryHandler.GetTrack(session.TrackId).ConfigureAwait(false);
        if (track is null || !track.Detectors.Any(x => x.Id == timerId))
        {
            throw new ValidationException("The timer isn't on the session's track.");
        }

        utcTime = utcTime.Kind == DateTimeKind.Local ? utcTime.ToUniversalTime() : DateTime.SpecifyKind(utcTime, DateTimeKind.Utc);
        if (!race.OwnsDetection(lane, utcTime))
        {
            throw new ValidationException("A race detection must be between the race's start and when it finished.");
        }
        if (utcTime > _clock.UtcNow)
        {
            throw new ValidationException("A detection can't be in the future.");
        }

        // Pinned to the race's session and pilot, as a manual detection would otherwise go to whoever is in the lane now.
        Detection detection = _repository.CreateNew(() => new Detection(detectionId, timerId, lane, utcTime, hardwareTime, clockEpoch));
        detection.OverrideSession(sessionId);
        detection.OverridePilot(racer.PilotId);
        detection.SetStatus(true);
        await _repository.Save<Detection, Guid>(detection).ConfigureAwait(false);
    }

    public async Task AddRacePass(Guid sessionId, Guid raceId, Guid pilotId, Guid detectionId, TimeSpan raceTime)
    {
        Query.Abstractions.Models.OpenPracticeRace race = await _timingQueryHandler.GetRace(raceId).ConfigureAwait(false) ?? throw new ArgumentException($"Race {raceId} does not exist.", nameof(raceId));
        if (race.SessionId != sessionId)
        {
            throw new ArgumentException($"Race {raceId} is not in session {sessionId}.", nameof(raceId));
        }
        Query.Abstractions.Models.OpenPracticeRacePilot pilot = race.Pilots.FirstOrDefault(x => x.PilotId == pilotId) ?? throw new ArgumentException("The pilot is not in this race.", nameof(pilotId));
        Guid timerId = race.LapGateTimerId ?? throw new InvalidOperationException("The session's track has no lap gate timer.");

        if (raceTime <= TimeSpan.Zero)
        {
            throw new ValidationException("A pass must be after the race started.");
        }
        DateTime utcTime = race.StartUtcTime + raceTime;
        if (race.EndUtcTime.HasValue && utcTime > race.EndUtcTime.Value)
        {
            throw new ValidationException("A pass can't be after the race was completed.");
        }
        if (utcTime > _clock.UtcNow)
        {
            throw new ValidationException("A pass can't be in the future.");
        }

        // Pinned to the race's session and pilot, as a manual detection would otherwise go to whoever is in the lane now.
        Detection detection = _repository.CreateNew(() => new Detection(detectionId, timerId, pilot.Lane, utcTime));
        detection.OverrideSession(sessionId);
        detection.OverridePilot(pilotId);
        detection.SetStatus(true);
        await _repository.Save<Detection, Guid>(detection).ConfigureAwait(false);
    }

    public Task CancelRace(Guid sessionId, Guid raceId) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticeSessionRacing racing = await _repository.Get<OpenPracticeSessionRacing, Guid>(sessionId).ConfigureAwait(false) ?? throw new ArgumentException($"Session {sessionId} has no races.", nameof(sessionId));
        racing.CancelRace(raceId, _clock.UtcNow);
        await _repository.Save<OpenPracticeSessionRacing, Guid>(racing).ConfigureAwait(false);
    });

    public Task CloneSession(Guid newId, Guid existingId, string newName) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticeSession? existingSession = await _repository.Get<OpenPracticeSession, Guid>(existingId).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {existingId} does not exist.", nameof(existingId));
        existingSession.Clone(newId, newName, null);
        await _repository.Save<OpenPracticeSession, Guid>(existingSession).ConfigureAwait(false);
    });

    public Task CloneSessionOnNewTrack(Guid newId, Guid existingId, string newName, Guid trackId) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticeSession? existingSession = await _repository.Get<OpenPracticeSession, Guid>(existingId).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {existingId} does not exist.", nameof(existingId));
        existingSession.Clone(newId, newName, trackId);
        await _repository.Save<OpenPracticeSession, Guid>(existingSession).ConfigureAwait(false);
    });

    public Task DisableLane(Guid sessionId, byte lane) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticeSessionLane? session = await _repository.Get<OpenPracticeSessionLane, OpenPracticeSessionLane.LaneKey>(new OpenPracticeSessionLane.LaneKey(sessionId, lane)).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
        session.DisableLane();
        await _repository.Save<OpenPracticeSessionLane, OpenPracticeSessionLane.LaneKey>(session).ConfigureAwait(false);
    });

    public Task EnableLane(Guid sessionId, byte lane) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticeSessionLane? session = await _repository.Get<OpenPracticeSessionLane, OpenPracticeSessionLane.LaneKey>(new OpenPracticeSessionLane.LaneKey(sessionId, lane)).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
        session.EnableLane();
        await _repository.Save<OpenPracticeSessionLane, OpenPracticeSessionLane.LaneKey>(session).ConfigureAwait(false);
    });
    public Task RenameSession(Guid sessionId, string name) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticeSession? session = await _repository.Get<OpenPracticeSession, Guid>(sessionId).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
        session.Rename(name);
        await _repository.Save<OpenPracticeSession, Guid>(session).ConfigureAwait(false);
    });

    public async Task AddPilot(Guid sessionId, Guid pilotId)
    {
        Query.Abstractions.Models.OpenPracticeSession current = await _timingQueryHandler.GetByIdAsync(sessionId).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
        if (current.AttendingPilots.Contains(pilotId))
        {
            return;
        }
        await ConcurrencyException.Retry(async () =>
        {
            OpenPracticeSession session = await _repository.Get<OpenPracticeSession, Guid>(sessionId).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
            session.AddPilot(pilotId);
            await _repository.Save<OpenPracticeSession, Guid>(session).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    public async Task RemovePilot(Guid sessionId, Guid pilotId)
    {
        Query.Abstractions.Models.OpenPracticeSession current = await _timingQueryHandler.GetByIdAsync(sessionId).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
        if (!current.AttendingPilots.Contains(pilotId))
        {
            return;
        }
        if (current.Lanes.Any(x => x.PilotId == pilotId))
        {
            throw new InvalidOperationException("Take the pilot off their lane before taking them out of the session.");
        }
        Query.Abstractions.Models.SessionTimingInformation timing = await _timingQueryHandler.GetTimingInformation(sessionId, current.TrackId).ConfigureAwait(false);
        if (timing.PilotDetections.ContainsKey(pilotId))
        {
            throw new InvalidOperationException("The pilot has timing in this session, so they can't be taken out of it.");
        }
        await ConcurrencyException.Retry(async () =>
        {
            OpenPracticeSession session = await _repository.Get<OpenPracticeSession, Guid>(sessionId).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
            session.RemovePilot(pilotId);
            await _repository.Save<OpenPracticeSession, Guid>(session).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    public Task ResetLanePilot(Guid sessionId, byte lane) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticeSessionLane? session = await _repository.Get<OpenPracticeSessionLane, OpenPracticeSessionLane.LaneKey>(new OpenPracticeSessionLane.LaneKey(sessionId, lane)).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
        session.ResetLanePilot();
        await _repository.Save<OpenPracticeSessionLane, OpenPracticeSessionLane.LaneKey>(session).ConfigureAwait(false);
    });

    public Task ScheduleSession(Guid id, Guid trackId, string name, TimeSpan? minimumLapTime, TimeSpan? maximumLapTime) => ConcurrencyException.Retry(async () =>
    {
        Query.Abstractions.Models.Track? track = await _trackQueryHandler.GetTrack(trackId).ConfigureAwait(false) ?? throw new ArgumentException($"Track with ID {trackId} does not exist.", nameof(trackId));
        OpenPracticeSession session = _repository.CreateNew<OpenPracticeSession>(() => new OpenPracticeSession(id, trackId, name, minimumLapTime, maximumLapTime));

        await _repository.Save<OpenPracticeSession, Guid>(session).ConfigureAwait(false);
    });

    public Task SetLanePilot(Guid sessionId, byte lane, Guid pilotId) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticeSessionLane? session = await _repository.Get<OpenPracticeSessionLane, OpenPracticeSessionLane.LaneKey>(new OpenPracticeSessionLane.LaneKey(sessionId, lane)).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
        session.SetLanePilot(pilotId);
        await _repository.Save<OpenPracticeSessionLane, OpenPracticeSessionLane.LaneKey>(session).ConfigureAwait(false);
    });

    public Task SwapLanePilot(Guid sessionId, byte fromLane, byte toLane) => ConcurrencyException.Retry(async () =>
    {
        if (fromLane == toLane)
        {
            return;
        }
        OpenPracticeSessionLane source = await _repository.Get<OpenPracticeSessionLane, OpenPracticeSessionLane.LaneKey>(new OpenPracticeSessionLane.LaneKey(sessionId, fromLane)).ConfigureAwait(false) ?? throw new ArgumentException($"Lane {fromLane} in session {sessionId} does not exist.", nameof(fromLane));
        OpenPracticeSessionLane target = await _repository.Get<OpenPracticeSessionLane, OpenPracticeSessionLane.LaneKey>(new OpenPracticeSessionLane.LaneKey(sessionId, toLane)).ConfigureAwait(false) ?? throw new ArgumentException($"Lane {toLane} in session {sessionId} does not exist.", nameof(toLane));
        source.SwapPilotWith(target);
        await _repository.Save<OpenPracticeSessionLane, OpenPracticeSessionLane.LaneKey>(source).ConfigureAwait(false);
        await _repository.Save<OpenPracticeSessionLane, OpenPracticeSessionLane.LaneKey>(target).ConfigureAwait(false);
    });

    public Task TuneLane(Guid sessionId, byte lane, byte? bandId, int frequencyInMhz) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticeSessionLane? session = await _repository.Get<OpenPracticeSessionLane, OpenPracticeSessionLane.LaneKey>(new OpenPracticeSessionLane.LaneKey(sessionId, lane)).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
        session.TuneLaneVideoFrequency(bandId, frequencyInMhz);
        await _repository.Save<OpenPracticeSessionLane, OpenPracticeSessionLane.LaneKey>(session).ConfigureAwait(false);
    });

    public Task SetMinimumLapTime(Guid sessionId, TimeSpan minimumLapTime) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticeSession? session = await _repository.Get<OpenPracticeSession, Guid>(sessionId).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
        session.SetMinimumLapTime(minimumLapTime);
        await _repository.Save<OpenPracticeSession, Guid>(session).ConfigureAwait(false);
    });

    public Task ResetMinimumLapTime(Guid sessionId) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticeSession? session = await _repository.Get<OpenPracticeSession, Guid>(sessionId).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
        session.ResetMinimumLapTime();
        await _repository.Save<OpenPracticeSession, Guid>(session).ConfigureAwait(false);
    });

    public Task SetMaximumLapTime(Guid sessionId, TimeSpan maximumLapTime) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticeSession? session = await _repository.Get<OpenPracticeSession, Guid>(sessionId).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
        session.SetMaximumLapTime(maximumLapTime);
        await _repository.Save<OpenPracticeSession, Guid>(session).ConfigureAwait(false);
    });

    public Task ResetMaximumLapTime(Guid sessionId) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticeSession? session = await _repository.Get<OpenPracticeSession, Guid>(sessionId).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
        session.ResetMaximumLapTime();
        await _repository.Save<OpenPracticeSession, Guid>(session).ConfigureAwait(false);
    });

    public Task SetPilotMinimumLapTime(Guid sessionId, Guid pilotId, TimeSpan minimumLapTime) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticePilotTiming? session = await _repository.Get<OpenPracticePilotTiming, OpenPracticePilotTiming.PilotKey>(new OpenPracticePilotTiming.PilotKey(sessionId, pilotId)).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
        session.SetMinimumLapTime(minimumLapTime);
        await _repository.Save<OpenPracticePilotTiming, OpenPracticePilotTiming.PilotKey>(session).ConfigureAwait(false);
    });

    public Task ResetPilotMinimumLapTime(Guid sessionId, Guid pilotId) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticePilotTiming? session = await _repository.Get<OpenPracticePilotTiming, OpenPracticePilotTiming.PilotKey>(new OpenPracticePilotTiming.PilotKey(sessionId, pilotId)).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
        session.ResetMinimumLapTime();
        await _repository.Save<OpenPracticePilotTiming, OpenPracticePilotTiming.PilotKey>(session).ConfigureAwait(false);
    });

    public Task SetPilotMaximumLapTime(Guid sessionId, Guid pilotId, TimeSpan maximumLapTime) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticePilotTiming? session = await _repository.Get<OpenPracticePilotTiming, OpenPracticePilotTiming.PilotKey>(new OpenPracticePilotTiming.PilotKey(sessionId, pilotId)).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
        session.SetMaximumLapTime(maximumLapTime);
        await _repository.Save<OpenPracticePilotTiming, OpenPracticePilotTiming.PilotKey>(session).ConfigureAwait(false);
    });

    public Task ResetPilotMaximumLapTime(Guid sessionId, Guid pilotId) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticePilotTiming? session = await _repository.Get<OpenPracticePilotTiming, OpenPracticePilotTiming.PilotKey>(new OpenPracticePilotTiming.PilotKey(sessionId, pilotId)).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
        session.ResetMaximumLapTime();
        await _repository.Save<OpenPracticePilotTiming, OpenPracticePilotTiming.PilotKey>(session).ConfigureAwait(false);
    });

    public Task MarkEndOfPilotPack(Guid sessionId, Guid pilotId, Guid packEndId, DateTime utcTime) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticePilotTiming? session = await _repository.Get<OpenPracticePilotTiming, OpenPracticePilotTiming.PilotKey>(new OpenPracticePilotTiming.PilotKey(sessionId, pilotId)).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
        session.MarkEndOfPilotPack(packEndId, utcTime);
        await _repository.Save<OpenPracticePilotTiming, OpenPracticePilotTiming.PilotKey>(session).ConfigureAwait(false);
    });

    public Task MarkEndOfPilotPackNow(Guid sessionId, Guid pilotId, Guid packEndId)
        => MarkEndOfPilotPack(sessionId, pilotId, packEndId, _clock.UtcNow);

    public Task RemoveEndOfPilotPack(Guid sessionId, Guid pilotId, Guid packEndId) => ConcurrencyException.Retry(async () =>
    {
        OpenPracticePilotTiming? session = await _repository.Get<OpenPracticePilotTiming, OpenPracticePilotTiming.PilotKey>(new OpenPracticePilotTiming.PilotKey(sessionId, pilotId)).ConfigureAwait(false) ?? throw new ArgumentException($"Session with ID {sessionId} does not exist.", nameof(sessionId));
        session.RemoveEndOfPilotPack(packEndId);
        await _repository.Save<OpenPracticePilotTiming, OpenPracticePilotTiming.PilotKey>(session).ConfigureAwait(false);
    });
}
