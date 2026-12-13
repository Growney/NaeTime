using EventDbLite.Abstractions;
using EventDbLite.Reactions.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using NaeTime.Command.Aggregates;
using NaeTime.Events.Domain;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;
using NaeTime.Query.Abstractions.Projections;
using System.Text.Json;

namespace NaeTime.Reactions;

public class TimingReactions
{
    private readonly IProjectionProvider _projectionProvider;
    private readonly IEventChannel _eventChannel;
    private readonly IPilotProjection _pilotProjection;

    // Registered as a singleton so these stay warm between events and each pull only reads the events written since the last one.
    private PulledAllStreamProjection<ISessionProjection>? _sessionProjection;
    private PulledAllStreamProjection<ITimingProjection>? _timingProjection;

    private readonly IServiceProvider _serviceProvider;

    // What's been published of each pilot's timing in a session, and of each race, so only what changed is published next time.
    private readonly Dictionary<(Guid SessionId, Guid PilotId), SessionPilotTimingInfo> _publishedTiming = new();
    private readonly Dictionary<Guid, string> _publishedRaces = new();
    // The timing as it was when this reaction last handled an event before starting, so what's published after a restart carries on
    // from what was published before it.
    private ITimingProjection? _publishedBaseline;
    private bool _publishedBaselineLoaded;

    public TimingReactions(IProjectionProvider projectionProvider, IEventChannel eventChannel, IPilotProjection pilotProjection, IServiceProvider serviceProvider)
    {
        _projectionProvider = projectionProvider;
        _eventChannel = eventChannel;
        _pilotProjection = pilotProjection;
        _serviceProvider = serviceProvider;
    }

    /// <summary>
    /// Publishes what changed in the pilot's timing since it was last published (the detections, laps and moments, see
    /// <see cref="PilotTimingChanges"/>), then <see cref="PilotsTimingChanged"/>, then any of the session's races that changed with it.
    /// The timing projection must already be pulled.
    /// </summary>
    private async Task PublishPilotTimingChanged(Guid sessionId, NaeTime.Events.Integration.Models.SessionType sessionType, Guid trackId, Guid pilotId)
    {
        ITimingProjection timing = _timingProjection!.Object;
        SessionPilotTimingInfo current = Freeze(timing.GetSessionPilotTimingInfo(sessionId, trackId, pilotId));
        SessionPilotTimingInfo? published = _publishedTiming.TryGetValue((sessionId, pilotId), out SessionPilotTimingInfo? known)
            ? known
            : (await GetPublishedBaseline())?.GetSessionPilotTimingInfo(sessionId, trackId, pilotId);

        foreach (object change in PilotTimingChanges.Between(sessionId, sessionType, trackId, pilotId, published, current))
        {
            await _eventChannel.PublishAsync(change.GetType(), change);
        }
        _publishedTiming[(sessionId, pilotId)] = current;

        await _eventChannel.PublishAsync(new PilotsTimingChanged(sessionId, sessionType, trackId, pilotId));
        await PublishRaceChanges(sessionId, sessionType);
    }

    /// <summary>A copy of the timing that doesn't change as the projection it came from is pulled on, so it can be kept.</summary>
    private static SessionPilotTimingInfo Freeze(SessionPilotTimingInfo timing) => new(
        timing.Moments.ToList(),
        new Dictionary<Guid, Query.Abstractions.Models.Detection>(timing.IndexedDetections),
        timing.LapGroups.Select(x => (IEnumerable<OpenPracticeLap>)x.ToList()).ToList(),
        new Dictionary<uint, OpenPracticeLapRecord>(timing.LapRecords),
        timing.LastLapGateDetectionId);

    /// <summary>Publishes <see cref="RaceChanged"/> for each of the session's races that's changed since it was last published.</summary>
    private async Task PublishRaceChanges(Guid sessionId, NaeTime.Events.Integration.Models.SessionType sessionType)
    {
        foreach (OpenPracticeRace race in _timingProjection!.Object.GetSessionRaces(sessionId))
        {
            string current = JsonSerializer.Serialize(race);
            string? published = _publishedRaces.TryGetValue(race.RaceId, out string? known)
                ? known
                : (await GetPublishedBaseline())?.GetRace(race.RaceId) is OpenPracticeRace baseline ? JsonSerializer.Serialize(baseline) : null;
            if (current == published)
            {
                continue;
            }
            _publishedRaces[race.RaceId] = current;
            await _eventChannel.PublishAsync(new RaceChanged(sessionId, sessionType, race));
        }
    }

    /// <summary>
    /// The timing as it was at the last event this reaction handled before it started: what had been published by then. Null when it
    /// hasn't handled any, so everything is new.
    /// </summary>
    private async Task<ITimingProjection?> GetPublishedBaseline()
    {
        if (_publishedBaselineLoaded)
        {
            return _publishedBaseline;
        }
        _publishedBaselineLoaded = true;

        using IServiceScope scope = _serviceProvider.CreateScope();
        IConstantReactionPositionStorage? positions = scope.ServiceProvider.GetKeyedService<IConstantReactionPositionStorage>("default");
        Position? handled = positions != null ? await positions.GetPositionAsync(nameof(TimingReactions)) : null;
        if (handled is Position position && position != Position.Start)
        {
            AllStreamProjection<ITimingProjection> projection = await _projectionProvider.CloneAsync<ITimingProjection>(position);
            _publishedBaseline = (await _projectionProvider.PullAsync(projection)).Object;
        }
        return _publishedBaseline;
    }

    /// <summary>
    /// Brings the timing projection up to date and stores it as the snapshot, so timing queries only need to read the events written after it.
    /// </summary>
    private async Task<PulledAllStreamProjection<ITimingProjection>> PullTimingProjection()
    {
        PulledAllStreamProjection<ITimingProjection> pulled = await _projectionProvider.CloneOrPull(_timingProjection);
        await _projectionProvider.PushAsync(pulled);
        return pulled;
    }

    private Task When(HardwareDetectionOccured detection) => HandleDetection(detection.Id, detection.Lane, detection.UtcTime);
    private Task When(DetectionManuallyTriggered detection) => HandleDetection(detection.Id, detection.Lane, detection.UtcTime);
    private async Task HandleDetection(Guid detectionId, byte lane, DateTime utcTime)
    {
        _sessionProjection = await _projectionProvider.CloneOrPull(_sessionProjection);

        var activeSession = _sessionProjection.Object.GetActiveSession();

        if (activeSession == null)
        {
            await _eventChannel.PublishAsync(new LiveDetectionOccurredWithNoActiveSession(detectionId));
            return;
        }

        await HandleSessionDetection(activeSession.Id, activeSession.Type, detectionId, activeSession.TrackId, lane, utcTime);
    }
    private async Task HandleSessionDetection(Guid sessionId, Query.Abstractions.Models.SessionType sessionType, Guid detectionId, Guid trackId, byte lane, DateTime utcTime)
    {
        var eventSessionType = GetEventSessionType(sessionType);

        await _eventChannel.PublishAsync(new LiveDetectionAssignedToSession(sessionId, eventSessionType, detectionId));

        _timingProjection = await PullTimingProjection();

        // The timing projection assigns the lane's pilot to the detection when it is recorded.
        var lanePilot = _timingProjection.Object.GetDetection(detectionId)?.PilotId;

        if (!lanePilot.HasValue)
        {
            return;
        }

        await _eventChannel.PublishAsync(new LiveDetectionAssignedToPilot(sessionId, eventSessionType, trackId, detectionId, lanePilot.Value));
        if (!await PublishRaceProgress(_timingProjection.Object, sessionId, eventSessionType, detectionId, lanePilot.Value, utcTime))
        {
            await PublishLapProgress(_timingProjection.Object, sessionId, eventSessionType, trackId, detectionId, lanePilot.Value);
        }
        await PublishPilotTimingChanged(sessionId, eventSessionType, trackId, lanePilot.Value);

        var lastDetection = _timingProjection.Object.GetLastPilotDetection(sessionId, trackId, lanePilot.Value);

        if (lastDetection?.Id != detectionId)
        {
            return;
        }

        await _eventChannel.PublishAsync(new PilotsMostRecentDetectionChanged(sessionId, eventSessionType, trackId, detectionId, lanePilot.Value, utcTime));
    }

    private async Task When(DetectionPilotOverridden detection)
    {
        // Pulling updates the projection in place so anything about the previous state must be read before it.
        var previousDetection = _timingProjection?.Object.GetDetection(detection.Id);
        var previousPilotId = previousDetection?.PilotId;
        var previousContext = await ResolveSessionAndTrack(previousDetection?.SessionId, previousDetection?.TrackId);
        var previousLastDetection = previousPilotId.HasValue && previousContext.HasValue
            ? _timingProjection?.Object.GetLastPilotDetection(previousContext.Value.sessionId, previousContext.Value.trackId, previousPilotId.Value)
            : null;

        _timingProjection = await PullTimingProjection();

        var currentDetection = _timingProjection.Object.GetDetection(detection.Id);
        if (currentDetection is null)
        {
            return;
        }

        var newPilotId = currentDetection.PilotId;

        var currentContext = await ResolveSessionAndTrack(currentDetection.SessionId, currentDetection.TrackId);

        if (!newPilotId.HasValue || !currentContext.HasValue || previousPilotId == newPilotId)
        {
            return;
        }

        var currentSessionType = GetEventSessionType(currentContext.Value.sessionType);

        if (previousPilotId.HasValue && previousContext.HasValue)
        {
            var previousSessionType = GetEventSessionType(previousContext.Value.sessionType);

            if (previousLastDetection?.Id == detection.Id)
            {
                var oldPilotNewLastDetection = _timingProjection.Object.GetLastPilotDetection(previousContext.Value.sessionId, previousContext.Value.trackId, previousPilotId.Value);
                if (oldPilotNewLastDetection is null)
                {
                    await _eventChannel.PublishAsync(new PilotsMostRecentDetectionCleared(previousContext.Value.sessionId, previousSessionType, previousContext.Value.trackId, previousPilotId.Value));
                }
                else
                {
                    await _eventChannel.PublishAsync(new PilotsMostRecentDetectionChanged(previousContext.Value.sessionId, previousSessionType, previousContext.Value.trackId, oldPilotNewLastDetection.Id, previousPilotId.Value, oldPilotNewLastDetection.UtcTime));
                }
            }

            await PublishPilotTimingChanged(previousContext.Value.sessionId, previousSessionType, previousContext.Value.trackId, previousPilotId.Value);
        }

        var newPilotLastDetection = _timingProjection.Object.GetLastPilotDetection(currentContext.Value.sessionId, currentContext.Value.trackId, newPilotId.Value);
        if (newPilotLastDetection?.Id == detection.Id)
        {
            await _eventChannel.PublishAsync(new PilotsMostRecentDetectionChanged(currentContext.Value.sessionId, currentSessionType, currentContext.Value.trackId, detection.Id, newPilotId.Value, currentDetection.UtcTime));
        }

        await PublishPilotTimingChanged(currentContext.Value.sessionId, currentSessionType, currentContext.Value.trackId, newPilotId.Value);
    }

    private async Task When(DetectionSessionOverridden detection)
    {
        // Pulling updates the projection in place so anything about the previous state must be read before it.
        var previousDetection = _timingProjection?.Object.GetDetection(detection.Id);
        var previousContext = await ResolveSessionAndTrack(previousDetection?.SessionId, previousDetection?.TrackId);
        var previousLastDetection = previousDetection?.PilotId is Guid previousPilotId && previousContext.HasValue
            ? _timingProjection?.Object.GetLastPilotDetection(previousContext.Value.sessionId, previousContext.Value.trackId, previousPilotId)
            : null;

        _timingProjection = await PullTimingProjection();

        var currentDetection = _timingProjection.Object.GetDetection(detection.Id);
        if (currentDetection is null || !currentDetection.PilotId.HasValue)
        {
            return;
        }

        var pilotId = currentDetection.PilotId.Value;
        var currentContext = await ResolveSessionAndTrack(currentDetection.SessionId, currentDetection.TrackId);

        if (!currentContext.HasValue)
        {
            return;
        }

        if (previousContext.HasValue && previousContext.Value.sessionId == currentContext.Value.sessionId && previousContext.Value.trackId == currentContext.Value.trackId)
        {
            return;
        }

        var currentSessionType = GetEventSessionType(currentContext.Value.sessionType);

        if (previousContext.HasValue)
        {

            var previousSessionType = GetEventSessionType(previousContext.Value.sessionType);
            if (previousLastDetection?.Id == detection.Id)
            {
                var oldSessionNewLastDetection = _timingProjection.Object.GetLastPilotDetection(previousContext.Value.sessionId, previousContext.Value.trackId, pilotId);
                if (oldSessionNewLastDetection is null)
                {
                    await _eventChannel.PublishAsync(new PilotsMostRecentDetectionCleared(previousContext.Value.sessionId, previousSessionType, previousContext.Value.trackId, pilotId));
                }
                else
                {
                    await _eventChannel.PublishAsync(new PilotsMostRecentDetectionChanged(previousContext.Value.sessionId, previousSessionType, previousContext.Value.trackId, oldSessionNewLastDetection.Id, pilotId, oldSessionNewLastDetection.UtcTime));
                }
            }

            await PublishPilotTimingChanged(previousContext.Value.sessionId, previousSessionType, previousContext.Value.trackId, pilotId);
        }

        var newSessionLastDetection = _timingProjection.Object.GetLastPilotDetection(currentContext.Value.sessionId, currentContext.Value.trackId, pilotId);
        if (newSessionLastDetection?.Id == detection.Id)
        {
            await _eventChannel.PublishAsync(new PilotsMostRecentDetectionChanged(currentContext.Value.sessionId, currentSessionType, currentContext.Value.trackId, detection.Id, pilotId, currentDetection.UtcTime));
        }

        await PublishPilotTimingChanged(currentContext.Value.sessionId, currentSessionType, currentContext.Value.trackId, pilotId);
    }

    private async Task When(DetectionStatusSet detection)
    {
        var previousTimingProjection = _timingProjection;
        var previousDetection = previousTimingProjection?.Object.GetDetection(detection.Id);
        // Races are built on demand, so the race before the change has to be built before pulling updates the projection in place.
        var previousRace = previousDetection?.SessionId is Guid previousSessionId ? previousTimingProjection?.Object.GetLatestRace(previousSessionId) : null;

        _timingProjection = await PullTimingProjection();

        var currentDetection = _timingProjection.Object.GetDetection(detection.Id);
        // Marking a detection valid that already was (as automatically decided) still changes the timing: a race pass held after the race
        // was done counts once its validity has been set.
        if (previousDetection is null || currentDetection is null || !currentDetection.PilotId.HasValue
            || (previousDetection.IsValid == currentDetection.IsValid && previousDetection.IsStatusSet == currentDetection.IsStatusSet))
        {
            return;
        }

        var context = await ResolveSessionAndTrack(currentDetection.SessionId, currentDetection.TrackId);
        if (!context.HasValue)
        {
            return;
        }

        var sessionType = GetEventSessionType(context.Value.sessionType);
        await PublishRaceDetectionValidityChanged(_timingProjection.Object, previousRace, context.Value.sessionId, sessionType, detection.Id, currentDetection.PilotId.Value, currentDetection.IsValid);
        await PublishPilotTimingChanged(context.Value.sessionId, sessionType, context.Value.trackId, currentDetection.PilotId.Value);
    }

    private async Task When(DetectionMoved detection)
    {
        // Pulling updates the projection in place so anything about the previous state must be read before it.
        // Moving a detection doesn't change its session, track or pilot.
        var previousDetection = _timingProjection?.Object.GetDetection(detection.Id);
        var previousContext = await ResolveSessionAndTrack(previousDetection?.SessionId, previousDetection?.TrackId);
        var previousLastDetection = previousDetection?.PilotId is Guid previousPilotId && previousContext.HasValue
            ? _timingProjection?.Object.GetLastPilotDetection(previousContext.Value.sessionId, previousContext.Value.trackId, previousPilotId)
            : null;

        _timingProjection = await PullTimingProjection();

        var currentDetection = _timingProjection.Object.GetDetection(detection.Id);

        if (currentDetection is null || !currentDetection.SessionId.HasValue || !currentDetection.PilotId.HasValue)
        {
            return;
        }

        var context = await ResolveSessionAndTrack(currentDetection.SessionId, currentDetection.TrackId);

        if (!context.HasValue)
        {
            return;
        }

        var currentLastDetection = _timingProjection.Object.GetLastPilotDetection(context.Value.sessionId, context.Value.trackId, currentDetection.PilotId.Value);
        var sessionType = GetEventSessionType(context.Value.sessionType);

        if (currentLastDetection?.Id == detection.Id)
        {
            await _eventChannel.PublishAsync(new PilotsMostRecentDetectionChanged(context.Value.sessionId, sessionType, context.Value.trackId, detection.Id, currentDetection.PilotId.Value, detection.UtcTime));
        }
        else if (previousLastDetection?.Id == detection.Id)
        {
            if (currentLastDetection is null)
            {
                await _eventChannel.PublishAsync(new PilotsMostRecentDetectionCleared(context.Value.sessionId, sessionType, context.Value.trackId, currentDetection.PilotId.Value));
            }
            else
            {
                await _eventChannel.PublishAsync(new PilotsMostRecentDetectionChanged(context.Value.sessionId, sessionType, context.Value.trackId, currentLastDetection.Id, currentDetection.PilotId.Value, currentLastDetection.UtcTime));
            }
        }

        await PublishPilotTimingChanged(context.Value.sessionId, sessionType, context.Value.trackId, currentDetection.PilotId.Value);
    }

    /// <summary>
    /// Publishes whether the detection started or completed a lap, including any lap records it set, so consumers such as the announcer don't need to query the timing.
    /// Detections that do neither (split detections, or ones discarded by the minimum lap time) publish nothing.
    /// </summary>
    private async Task PublishLapProgress(ITimingProjection timing, Guid sessionId, NaeTime.Events.Integration.Models.SessionType sessionType, Guid trackId, Guid detectionId, Guid pilotId)
    {
        SessionTimingInformation timingInfo = timing.GetSessionTimingInfo(sessionId, trackId);

        if (!timingInfo.Moments.TryGetValue(pilotId, out IEnumerable<TimingMoment>? pilotMoments)
            || !timingInfo.PilotLapGroups.TryGetValue(pilotId, out IEnumerable<IEnumerable<OpenPracticeLap>>? lapGroups))
        {
            return;
        }

        string? pilotName = GetPilotName(pilotId);

        OpenPracticeLap? completedLap = lapGroups.SelectMany(x => x).FirstOrDefault(lap => lap.EndDetection.Id == detectionId);
        if (completedLap is not null)
        {
            await _eventChannel.PublishAsync(new LiveLapCompleted(sessionId, sessionType, trackId, detectionId, pilotId, pilotName, completedLap.Duration, GetRecordsSetByDetection(timingInfo, pilotId, detectionId)));
            return;
        }

        bool startedLap = pilotMoments.Any(moment => moment.MomentId == detectionId
            && moment.Type is TimingMoment.TimingMomentType.LapStarted or TimingMoment.TimingMomentType.LapInvalidatedDueToMaximumLapTime);

        if (startedLap)
        {
            await _eventChannel.PublishAsync(new LiveLapStarted(sessionId, sessionType, trackId, detectionId, pilotId, pilotName));
        }
    }

    // Passes added by a marshal when reviewing a race are in the past; only call out passes as they happen.
    private static readonly TimeSpan _liveRacePassAge = TimeSpan.FromSeconds(10);

    /// <summary>
    /// While a race is running its pilots' passes are called out as race progress rather than practice laps, so no lap times are announced.
    /// Laps carry on being counted (and called out) past the race's lap count, so the marshal can hear when a false detection has
    /// put a pilot ahead of where they really are. Pilots going down, and every pilot being done, are called out by the
    /// <see cref="RaceTimeoutNotifier"/>. The race isn't finished here though: the marshal reviews it and completes it once they're happy with it.
    /// </summary>
    /// <returns>True when the detection belongs to a running race, so it mustn't also be published as practice lap progress.</returns>
    private async Task<bool> PublishRaceProgress(ITimingProjection timing, Guid sessionId, NaeTime.Events.Integration.Models.SessionType sessionType, Guid detectionId, Guid pilotId, DateTime utcTime)
    {
        OpenPracticeRace? race = timing.GetLatestRace(sessionId);
        if (race is null || race.Status != OpenPracticeRaceStatus.Running || utcTime < race.StartUtcTime)
        {
            return false;
        }

        OpenPracticeRacePilot? racePilot = race.Pilots.FirstOrDefault(x => x.PilotId == pilotId);
        if (racePilot is null)
        {
            return false;
        }

        if (DateTime.UtcNow - utcTime > _liveRacePassAge)
        {
            return true;
        }

        if (racePilot.Holeshot?.Id == detectionId)
        {
            await _eventChannel.PublishAsync(new RaceHoleshot(sessionId, sessionType, race.RaceId, detectionId, pilotId, GetPilotName(pilotId)));
        }
        else if (racePilot.Laps.Concat(racePilot.ExtraLaps).FirstOrDefault(x => x.EndDetection.Id == detectionId) is OpenPracticeRaceLap lap)
        {
            await _eventChannel.PublishAsync(new RaceLapCompleted(sessionId, sessionType, race.RaceId, detectionId, pilotId, GetPilotName(pilotId), lap.LapNumber, race.LapCount, lap.Duration));
        }

        return true;
    }

    /// <summary>
    /// Calls out a marshal invalidating (or restoring) a race pilot's lap gate pass while the race is running, with the laps the pilot
    /// now has left. The <see cref="RaceTimeoutNotifier"/> calls out every pilot being done if the change leaves nothing left to race.
    /// </summary>
    /// <param name="previousRace">The race as it was before the change, built before the projection was pulled. Null when there's no earlier state to compare against (such as just after a restart), so nothing is called out.</param>
    private async Task PublishRaceDetectionValidityChanged(ITimingProjection timing, OpenPracticeRace? previousRace, Guid sessionId, NaeTime.Events.Integration.Models.SessionType sessionType, Guid detectionId, Guid pilotId, bool isValid)
    {
        OpenPracticeRace? race = timing.GetLatestRace(sessionId);
        if (race is null || previousRace is null || race.RaceId != previousRace.RaceId || race.Status != OpenPracticeRaceStatus.Running)
        {
            return;
        }

        OpenPracticeRacePilot? racePilot = race.Pilots.FirstOrDefault(x => x.PilotId == pilotId);
        if (racePilot is null || !racePilot.Passes.Any(x => x.Detection.Id == detectionId))
        {
            return;
        }

        await _eventChannel.PublishAsync(new RaceDetectionValidityChanged(sessionId, sessionType, race.RaceId, detectionId, pilotId, GetPilotName(pilotId), isValid, (uint)racePilot.LapsCompleted, race.LapCount));
    }

    private static List<LiveLapRecord> GetRecordsSetByDetection(SessionTimingInformation timingInfo, Guid pilotId, Guid detectionId)
    {
        List<LiveLapRecord> records = new();

        if (!timingInfo.PilotLapRecords.TryGetValue(pilotId, out IDictionary<uint, OpenPracticeLapRecord>? pilotRecords))
        {
            return records;
        }

        foreach (OpenPracticeLapRecord record in pilotRecords.Values.Where(record => record.IncludedLaps.LastOrDefault()?.EndDetection.Id == detectionId).OrderBy(record => record.LapCount))
        {
            bool isSessionRecord = timingInfo.SessionLapRecords.TryGetValue(record.LapCount, out IEnumerable<OpenPracticeLapRecord>? sessionRecords)
                && record.Record <= sessionRecords.Min(sessionRecord => sessionRecord.Record);

            records.Add(new LiveLapRecord(record.LapCount, record.Record, isSessionRecord));
        }

        return records;
    }

    private string? GetPilotName(Guid pilotId)
    {
        Query.Abstractions.Models.Pilot? pilot = _pilotProjection.GetPilotById(pilotId);
        return pilot?.Callsign ?? pilot?.Firstname ?? pilot?.Lastname;
    }

    private Task When(OpenPracticePilotPackEndAdded added) => PublishPilotsTimingChanged(added.SessionId, added.PilotId);
    private Task When(OpenPracticePilotPackEndRemoved removed) => PublishPilotsTimingChanged(removed.SessionId, removed.PilotId);

    // A pilot's own lap limits are published so clients can keep their copy without querying for it, then the timing they change.
    private Task When(OpenPracticeSessionPilotMinimumLapTimeSet set) => PublishPilotMinimumLapTimeChanged(set.SessionId, set.PilotId, set.MinimumLapTime);
    private Task When(OpenPracticeSessionPilotMinimumLapTimeReset reset) => PublishPilotMinimumLapTimeChanged(reset.SessionId, reset.PilotId, null);
    private Task When(OpenPracticeSessionPilotMaximumLapTimeSet set) => PublishPilotMaximumLapTimeChanged(set.SessionId, set.PilotId, set.MaximumLapTime);
    private Task When(OpenPracticeSessionPilotMaximumLapTimeReset reset) => PublishPilotMaximumLapTimeChanged(reset.SessionId, reset.PilotId, null);

    private async Task PublishPilotMinimumLapTimeChanged(Guid sessionId, Guid pilotId, TimeSpan? minimumLapTime)
    {
        var context = await ResolveSessionAndTrack(sessionId, null);
        if (context.HasValue)
        {
            await _eventChannel.PublishAsync(new PilotMinimumLapTimeChanged(context.Value.sessionId, GetEventSessionType(context.Value.sessionType), pilotId, minimumLapTime));
        }
        await PublishPilotsTimingChanged(sessionId, pilotId);
    }

    private async Task PublishPilotMaximumLapTimeChanged(Guid sessionId, Guid pilotId, TimeSpan? maximumLapTime)
    {
        var context = await ResolveSessionAndTrack(sessionId, null);
        if (context.HasValue)
        {
            await _eventChannel.PublishAsync(new PilotMaximumLapTimeChanged(context.Value.sessionId, GetEventSessionType(context.Value.sessionType), pilotId, maximumLapTime));
        }
        await PublishPilotsTimingChanged(sessionId, pilotId);
    }

    // Session-wide lap time limits change the timing of every pilot in the session.
    private Task When(OpenPracticeSessionMinimumLapTimeSet set) => PublishAllPilotsTimingChanged(set.SessionId);
    private Task When(OpenPracticeSessionMinimumLapTimeReset reset) => PublishAllPilotsTimingChanged(reset.SessionId);
    private Task When(OpenPracticeSessionMaximumLapTimeSet set) => PublishAllPilotsTimingChanged(set.SessionId);
    private Task When(OpenPracticeSessionMaximumLapTimeReset reset) => PublishAllPilotsTimingChanged(reset.SessionId);

    private async Task PublishAllPilotsTimingChanged(Guid sessionId)
    {
        var context = await ResolveSessionAndTrack(sessionId, null);
        if (!context.HasValue)
        {
            return;
        }

        _timingProjection = await PullTimingProjection();

        var sessionType = GetEventSessionType(context.Value.sessionType);
        foreach (Guid pilotId in _timingProjection.Object.GetSessionPilots(context.Value.sessionId, context.Value.trackId))
        {
            await PublishPilotTimingChanged(context.Value.sessionId, sessionType, context.Value.trackId, pilotId);
        }
    }

    private async Task PublishPilotsTimingChanged(Guid sessionId, Guid pilotId)
    {
        var context = await ResolveSessionAndTrack(sessionId, null);
        if (!context.HasValue)
        {
            return;
        }

        _timingProjection = await PullTimingProjection();

        var sessionType = GetEventSessionType(context.Value.sessionType);
        await PublishPilotTimingChanged(context.Value.sessionId, sessionType, context.Value.trackId, pilotId);
    }

    // On a new track the session's timing is worked out from the detections on it, so every pilot's timing changes.
    private async Task When(OpenPracticeSessionTrackChanged changed)
    {
        var context = await ResolveSessionAndTrack(changed.SessionId, changed.NewTrackId);
        if (!context.HasValue)
        {
            return;
        }

        _timingProjection = await PullTimingProjection();

        var sessionType = GetEventSessionType(context.Value.sessionType);
        IEnumerable<Guid> pilots = _timingProjection.Object.GetSessionPilots(changed.SessionId, changed.NewTrackId)
            .Concat(_publishedTiming.Keys.Where(x => x.SessionId == changed.SessionId).Select(x => x.PilotId))
            .Distinct()
            .ToList();
        foreach (Guid pilotId in pilots)
        {
            await PublishPilotTimingChanged(changed.SessionId, sessionType, changed.NewTrackId, pilotId);
        }
    }

    private Task When(OpenPracticeRaceConfigured configured) => PublishRaceChanged(configured.SessionId);
    private Task When(OpenPracticeRaceCountdownStarted started) => PublishRaceChanged(started.SessionId);
    private Task When(OpenPracticeRaceFinished finished) => PublishRaceChanged(finished.SessionId);
    private Task When(OpenPracticeRaceCancelled cancelled) => PublishRaceChanged(cancelled.SessionId);

    private async Task PublishRaceChanged(Guid sessionId)
    {
        var context = await ResolveSessionAndTrack(sessionId, null);
        if (!context.HasValue)
        {
            return;
        }

        _timingProjection = await PullTimingProjection();
        await PublishRaceChanges(sessionId, GetEventSessionType(context.Value.sessionType));
    }

    private async Task<(Guid sessionId, Query.Abstractions.Models.SessionType sessionType, Guid trackId)?> ResolveSessionAndTrack(Guid? sessionId, Guid? trackId)
    {
        if (!sessionId.HasValue)
        {
            return null;
        }

        _sessionProjection = await _projectionProvider.CloneOrPull(_sessionProjection);

        var sessionInfo = _sessionProjection.Object.GetSessionById(sessionId.Value);
        if (sessionInfo is null)
        {
            return null;
        }

        return (sessionInfo.Id, sessionInfo.Type, trackId ?? sessionInfo.TrackId);
    }

    private NaeTime.Events.Integration.Models.SessionType GetEventSessionType(Query.Abstractions.Models.SessionType sessionType) =>
        sessionType switch
        {
            SessionType.OpenPractice => Events.Integration.Models.SessionType.OpenPractice,
            _ => throw new NotImplementedException()
        };
}
