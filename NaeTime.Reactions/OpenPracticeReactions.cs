using EventDbLite.Abstractions;
using NaeTime.Command.Abstractions;
using NaeTime.Command.Aggregates;
using NaeTime.Events.Domain;
using NaeTime.Query.Abstractions;

namespace NaeTime.Reactions;

internal class OpenPracticeReactions
{
    private readonly IImmersionRCLapRFCommandHandler _immersionRCLapRFCommandHandler;
    private readonly INaeTimeNodeCommandHandler _naeTimeNodeCommandHandler;
    private readonly IHardwareQueryHandler _hardwareQueryHandler;
    private readonly ITimingQueryHandler _openPracticeQueryHandler;
    private readonly ITrackQueryHandler _trackQueryHandler;
    private readonly ISessionQueryHandler _sessionQueryHandler;
    private readonly IFPVGateCommandHandler _fpvGateCommandHandler;
    private readonly IAggregateRepository _aggregateRepository;

    public OpenPracticeReactions(IAggregateRepository aggregateRepository, IImmersionRCLapRFCommandHandler immersionRCLapRFCommandHandler, INaeTimeNodeCommandHandler naeTimeNodeCommandHandler, IFPVGateCommandHandler fpvGateCommandHandler, IHardwareQueryHandler hardwareQueryHandler, ITimingQueryHandler openPracticeQueryHandler, ITrackQueryHandler trackQueryHandler, ISessionQueryHandler sessionQueryHandler)
    {
        _immersionRCLapRFCommandHandler = immersionRCLapRFCommandHandler;
        _naeTimeNodeCommandHandler = naeTimeNodeCommandHandler;
        _fpvGateCommandHandler = fpvGateCommandHandler;
        _hardwareQueryHandler = hardwareQueryHandler;
        _openPracticeQueryHandler = openPracticeQueryHandler;
        _trackQueryHandler = trackQueryHandler;
        _sessionQueryHandler = sessionQueryHandler;
        _aggregateRepository = aggregateRepository;
    }

    private async Task When(OpenPracticeSessionScheduled schedule)
    {
        NaeTime.Query.Abstractions.Models.Track? track = await _trackQueryHandler.GetTrack(schedule.TrackId);

        if (track == null)
        {
            return;
        }
        
        for (byte currentLane = 0; currentLane < track.MaxLanes; currentLane++)
        {
            OpenPracticeSessionLane lane = _aggregateRepository.CreateNew<OpenPracticeSessionLane>(() => new OpenPracticeSessionLane(schedule.SessionId, currentLane, Hardware.Frequency.Band.R.Id, Hardware.Frequency.Band.R.Frequencies.ElementAt(currentLane).FrequencyInMhz));
            await _aggregateRepository.Save<OpenPracticeSessionLane,OpenPracticeSessionLane.LaneKey>(lane);
        }
    }

    private async Task When(OpenPracticeSessionTrackChanged changed)
    {
        NaeTime.Query.Abstractions.Models.Track? newTrack = await _trackQueryHandler.GetTrack(changed.NewTrackId);

        if (newTrack == null)
        {
            throw new Exception("Invalid new track for change");
        }

        NaeTime.Query.Abstractions.Models.Track? oldTrack = await _trackQueryHandler.GetTrack(changed.OldTrackId);

        if (oldTrack == null)
        {
            throw new Exception("Invalid old track for change");
        }

        await ResizeSessionLanes(changed.SessionId, oldTrack.MaxLanes, newTrack.MaxLanes);
    }

    // A timer can report a different number of lanes after it was added (an FPVGate's receiver was changed, a node's modules were
    // reconfigured), which changes how many lanes its tracks have, so the sessions on them follow it as they do a track change.
    private Task When(FPVGateLaneCountChanged changed) => FollowTimerLaneCount(changed.TimerId, changed.Lanes);
    private Task When(NaeTimeNodeLaneCountChanged changed) => FollowTimerLaneCount(changed.TimerId, changed.Lanes);

    // Reactions carry on from where they were, so a lane count that changed before this reaction followed it (or while it couldn't)
    // is caught up with when the timer next connects. The sessions' new lanes are set up on the timers as they're added.
    private Task When(TimerConnected connected) => FollowTimerLaneCount(connected.TimerId, null);

    /// <param name="reportedLanes">
    /// The timer's new lane count, which the projections may not have yet. Its lanes are then set up for the active session, as
    /// lanes it didn't have before were skipped. Null to use the lane count the projections have.
    /// </param>
    private async Task FollowTimerLaneCount(Guid timerId, byte? reportedLanes)
    {
        Guid? activeSessionId = (await _sessionQueryHandler.GetActiveSession())?.Id;

        foreach (NaeTime.Query.Abstractions.Models.Session session in await _sessionQueryHandler.GetAllSessions())
        {
            if (session.Type != NaeTime.Query.Abstractions.Models.SessionType.OpenPractice)
            {
                continue;
            }

            NaeTime.Query.Abstractions.Models.Track? track = await _trackQueryHandler.GetTrack(session.TrackId);
            NaeTime.Query.Abstractions.Models.Detector? timer = track?.Detectors.FirstOrDefault(x => x.Id == timerId);
            if (track is null || timer is null)
            {
                continue;
            }

            NaeTime.Query.Abstractions.Models.OpenPracticeSession? openPractice = await _openPracticeQueryHandler.GetByIdAsync(session.Id);
            if (openPractice is null)
            {
                continue;
            }

            byte timerLanes = reportedLanes ?? timer.SupportedLanes;
            byte trackLanes = track.Detectors.Max(x => x.Id == timerId ? timerLanes : x.SupportedLanes);
            byte sessionLanes = openPractice.Lanes.Count == 0 ? (byte)0 : (byte)(openPractice.Lanes.Max(x => x.Lane) + 1);
            await ResizeSessionLanes(session.Id, sessionLanes, trackLanes);

            if (reportedLanes is null || session.Id != activeSessionId)
            {
                continue;
            }

            // The timer's new lanes are set up as the session has them, or as a lane that was just added has them
            NaeTime.Query.Abstractions.Models.Detector resized = timer with { SupportedLanes = timerLanes };
            for (byte lane = 0; lane < timerLanes; lane++)
            {
                NaeTime.Query.Abstractions.Models.OpenPracticeLane? sessionLane = openPractice.Lanes.FirstOrDefault(x => x.Lane == lane);
                if (sessionLane is not null)
                {
                    await SetupDetectorLane(resized, lane, sessionLane.IsEnabled, sessionLane.BandId, sessionLane.FrequencyInMHz);
                }
                else
                {
                    await SetupDetectorLane(resized, lane, true, Hardware.Frequency.Band.R.Id, DefaultFrequencyInMHz(lane));
                }
            }
        }
    }

    // Raceband has a channel for each of the first eight lanes; any past those share the last
    private static int DefaultFrequencyInMHz(byte lane)
        => Hardware.Frequency.Band.R.Frequencies.Take(lane + 1).Last().FrequencyInMhz;

    /// <summary>
    /// Adds the lanes a session doesn't have up to <paramref name="lanes"/>, and disables those from there up to
    /// <paramref name="previousLanes"/>. Lanes that come back keep what they had, including being disabled.
    /// </summary>
    private async Task ResizeSessionLanes(Guid sessionId, byte previousLanes, byte lanes)
    {
        for (byte lane = lanes; lane < previousLanes; lane++)
        {
            OpenPracticeSessionLane? sessionLane = await _aggregateRepository.Get<OpenPracticeSessionLane, OpenPracticeSessionLane.LaneKey>(new OpenPracticeSessionLane.LaneKey(sessionId, lane));
            if (sessionLane != null)
            {
                sessionLane.DisableLane();
                await _aggregateRepository.Save<OpenPracticeSessionLane, OpenPracticeSessionLane.LaneKey>(sessionLane);
            }
        }

        for (byte lane = previousLanes; lane < lanes; lane++)
        {
            OpenPracticeSessionLane? sessionLane = await _aggregateRepository.Get<OpenPracticeSessionLane, OpenPracticeSessionLane.LaneKey>(new OpenPracticeSessionLane.LaneKey(sessionId, lane));
            if (sessionLane == null)
            {
                byte newLane = lane;
                sessionLane = _aggregateRepository.CreateNew<OpenPracticeSessionLane>(() => new OpenPracticeSessionLane(sessionId, newLane, Hardware.Frequency.Band.R.Id, DefaultFrequencyInMHz(newLane)));
                await _aggregateRepository.Save<OpenPracticeSessionLane, OpenPracticeSessionLane.LaneKey>(sessionLane);
            }
        }
    }

    private async Task When(OpenPracticeSessionActivated activated)
    {
        NaeTime.Query.Abstractions.Models.OpenPracticeSession? session = await _openPracticeQueryHandler.GetByIdAsync(activated.SessionId);

        if (session is null)
        {
            return;
        }

        NaeTime.Query.Abstractions.Models.Track? track = await _trackQueryHandler.GetTrack(session.TrackId);

        if (track is null)
        {
            return;
        }

        foreach (NaeTime.Query.Abstractions.Models.OpenPracticeLane lane in session.Lanes)
        {
            await SetupDetectorLanes(track, lane.Lane, lane.IsEnabled, lane.BandId, lane.FrequencyInMHz);
        }
    }

    /// <summary>
    /// Lanes are created asynchronously after a session is scheduled, so a session can be activated before all of its lanes exist.
    /// Set up any lane configured while its session is already active so the detectors don't miss it.
    /// </summary>
    private async Task When(OpenPracticeSessionLaneConfigured configured)
    {
        NaeTime.Query.Abstractions.Models.Session? activeSession = await _sessionQueryHandler.GetActiveSession();
        if (activeSession is null || activeSession.Id != configured.SessionId)
        {
            return;
        }

        NaeTime.Query.Abstractions.Models.Track? track = await _trackQueryHandler.GetTrack(activeSession.TrackId);

        if (track is null)
        {
            return;
        }

        await SetupDetectorLanes(track, configured.Lane, true, configured.BandId, configured.FrequencyInMHz);
    }

    private async Task SetupDetectorLanes(NaeTime.Query.Abstractions.Models.Track track, byte lane, bool isEnabled, byte? bandId, int frequencyInMHz)
    {
        foreach (NaeTime.Query.Abstractions.Models.Detector detector in track.Detectors)
        {
            await SetupDetectorLane(detector, lane, isEnabled, bandId, frequencyInMHz);
        }
    }

    private async Task SetupDetectorLane(NaeTime.Query.Abstractions.Models.Detector detector, byte lane, bool isEnabled, byte? bandId, int frequencyInMHz)
    {
        if (lane >= detector.SupportedLanes)
        {
            return;
        }
        if (detector.Type.HasFlag(NaeTime.Query.Abstractions.Models.DetectorType.ImmersionRC))
        {
            await _immersionRCLapRFCommandHandler.SetupLaneForSession(detector.Id, lane, isEnabled, bandId, frequencyInMHz);
        }
        if (detector.Type.HasFlag(NaeTime.Query.Abstractions.Models.DetectorType.NaeTime))
        {
            await _naeTimeNodeCommandHandler.SetupLaneForSession(detector.Id, lane, isEnabled, bandId, frequencyInMHz);
        }
        if (detector.Type.HasFlag(NaeTime.Query.Abstractions.Models.DetectorType.FPVGate))
        {
            await _fpvGateCommandHandler.SetupLaneForSession(detector.Id, lane, isEnabled, bandId, frequencyInMHz);
        }
    }

    private async Task When(OpenPracticeSessionCloned cloned)
    {
        var oldSession = await _openPracticeQueryHandler.GetByIdAsync(cloned.SessionId);

        if(oldSession == null)
        {
            return;
        }

        var newSession = _aggregateRepository.CreateNew<Command.Aggregates.OpenPracticeSession>(() => new Command.Aggregates.OpenPracticeSession(cloned.NewSessionId, oldSession.TrackId, oldSession.Name + " - clone", oldSession.MinimumLapTime, oldSession.MaximumLapTime));

        await _aggregateRepository.Save<Command.Aggregates.OpenPracticeSession>(newSession);
    }

    private async Task When(OpenPracticeSessionLanePilotSet pilot)
    {
        OpenPracticePilotTiming pilotTiming = await _aggregateRepository.Get<OpenPracticePilotTiming, OpenPracticePilotTiming.PilotKey>(new OpenPracticePilotTiming.PilotKey(pilot.SessionId, pilot.PilotId))
            ?? _aggregateRepository.CreateNew<OpenPracticePilotTiming>(() => new OpenPracticePilotTiming(pilot.SessionId, pilot.PilotId));

        await _aggregateRepository.Save<OpenPracticePilotTiming, OpenPracticePilotTiming.PilotKey>(pilotTiming);
    }

    private async Task When(OpenPracticeSessionLaneVideoFrequencyTuned tuned)
    {
        NaeTime.Query.Abstractions.Models.Session? activeSession = await _sessionQueryHandler.GetActiveSession();
        if (activeSession is null || activeSession.Id != tuned.SessionId)
        {
            return;
        }

        NaeTime.Query.Abstractions.Models.OpenPracticeSession? session = await _openPracticeQueryHandler.GetByIdAsync(tuned.SessionId);

        if (session is null)
        {
            return;
        }

        NaeTime.Query.Abstractions.Models.Track? track = await _trackQueryHandler.GetTrack(session.TrackId);

        if (track is null)
        {
            return;
        }

        foreach (Query.Abstractions.Models.Detector detector in track.Detectors)
        {
            // A timer with fewer lanes than the session (such as a single node gate) has no such lane to tune
            if (tuned.Lane >= detector.SupportedLanes)
            {
                continue;
            }
            if (detector.Type.HasFlag(Query.Abstractions.Models.DetectorType.ImmersionRC))
            {
                await _immersionRCLapRFCommandHandler.RequestLaneFrequency(detector.Id, tuned.Lane, tuned.BandId, tuned.FrequencyInMHz);
            }
            else if (detector.Type.HasFlag(Query.Abstractions.Models.DetectorType.NaeTime))
            {
                await _naeTimeNodeCommandHandler.RequestLaneFrequency(detector.Id, tuned.Lane, tuned.BandId, tuned.FrequencyInMHz);
            }
            else if (detector.Type.HasFlag(Query.Abstractions.Models.DetectorType.FPVGate))
            {
                await _fpvGateCommandHandler.RequestLaneFrequency(detector.Id, tuned.Lane, tuned.BandId, tuned.FrequencyInMHz);
            }
        }
    }
    private async Task When(OpenPracticeSessionLaneStatusSet status)
    {
        NaeTime.Query.Abstractions.Models.Session? activeSession = await _sessionQueryHandler.GetActiveSession();
        if (activeSession is null || activeSession.Id != status.SessionId)
        {
            return;
        }

        NaeTime.Query.Abstractions.Models.OpenPracticeSession? session = await _openPracticeQueryHandler.GetByIdAsync(status.SessionId);

        if (session is null)
        {
            return;
        }

        NaeTime.Query.Abstractions.Models.Track? track = await _trackQueryHandler.GetTrack(session.TrackId);

        if (track is null)
        {
            return;
        }

        foreach (Query.Abstractions.Models.Detector detector in track.Detectors)
        {
            if (status.Lane >= detector.SupportedLanes)
            {
                continue;
            }
            if (detector.Type.HasFlag(Query.Abstractions.Models.DetectorType.ImmersionRC))
            {
                await _immersionRCLapRFCommandHandler.RequestLaneStatus(detector.Id, status.Lane, status.IsEnabled);
            }
            else if (detector.Type.HasFlag(Query.Abstractions.Models.DetectorType.NaeTime))
            {
                await _naeTimeNodeCommandHandler.RequestLaneStatus(detector.Id, status.Lane, status.IsEnabled);
            }
            else if (detector.Type.HasFlag(Query.Abstractions.Models.DetectorType.FPVGate))
            {
                await _fpvGateCommandHandler.RequestLaneStatus(detector.Id, status.Lane, status.IsEnabled);
            }
        }
    }
}
