using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Domain;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Reactions;

/// <summary>
/// Keeps every timer tuned to the active tuning profile: its defaults, its timer and timer lane overrides, and the overrides of the
/// pilot flying each lane of the active session (on the timers on the session's track). Only values that differ from what a timer
/// lane was last asked for are sent; the lane aggregates then keep them on the timers across connection loss.
/// </summary>
internal class TuningReactions
{
    private readonly ILogger<TuningReactions> _logger;
    private readonly ITuningQueryHandler _tuningQueryHandler;
    private readonly IHardwareQueryHandler _hardwareQueryHandler;
    private readonly ISessionQueryHandler _sessionQueryHandler;
    private readonly ITimingQueryHandler _openPracticeQueryHandler;
    private readonly ITrackQueryHandler _trackQueryHandler;
    private readonly INaeTimeNodeCommandHandler _naeTimeNodeCommandHandler;
    private readonly IImmersionRCLapRFCommandHandler _immersionRCLapRFCommandHandler;
    private readonly IFPVGateCommandHandler _fpvGateCommandHandler;

    public TuningReactions(ILogger<TuningReactions> logger, ITuningQueryHandler tuningQueryHandler, IHardwareQueryHandler hardwareQueryHandler, ISessionQueryHandler sessionQueryHandler,
        ITimingQueryHandler openPracticeQueryHandler, ITrackQueryHandler trackQueryHandler, INaeTimeNodeCommandHandler naeTimeNodeCommandHandler,
        IImmersionRCLapRFCommandHandler immersionRCLapRFCommandHandler, IFPVGateCommandHandler fpvGateCommandHandler)
    {
        _fpvGateCommandHandler = fpvGateCommandHandler ?? throw new ArgumentNullException(nameof(fpvGateCommandHandler));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _tuningQueryHandler = tuningQueryHandler ?? throw new ArgumentNullException(nameof(tuningQueryHandler));
        _hardwareQueryHandler = hardwareQueryHandler ?? throw new ArgumentNullException(nameof(hardwareQueryHandler));
        _sessionQueryHandler = sessionQueryHandler ?? throw new ArgumentNullException(nameof(sessionQueryHandler));
        _openPracticeQueryHandler = openPracticeQueryHandler ?? throw new ArgumentNullException(nameof(openPracticeQueryHandler));
        _trackQueryHandler = trackQueryHandler ?? throw new ArgumentNullException(nameof(trackQueryHandler));
        _naeTimeNodeCommandHandler = naeTimeNodeCommandHandler ?? throw new ArgumentNullException(nameof(naeTimeNodeCommandHandler));
        _immersionRCLapRFCommandHandler = immersionRCLapRFCommandHandler ?? throw new ArgumentNullException(nameof(immersionRCLapRFCommandHandler));
    }

    // A different profile
    private Task When(TuningProfileActivated _) => ApplyActiveProfile();

    // The active profile changing. Every timer is checked, but only what changed is sent.
    private Task When(TuningProfileNaeTimeNodeDefaultsSet e) => ApplyIfActive(e.ProfileId);
    private Task When(TuningProfileNaeTimeNodeLaneDefaultsSet e) => ApplyIfActive(e.ProfileId);
    private Task When(TuningProfileImmersionRCLapRFLaneDefaultsSet e) => ApplyIfActive(e.ProfileId);
    private Task When(TuningProfileNaeTimeNodeOverrideSet e) => ApplyIfActive(e.ProfileId);
    private Task When(TuningProfileNaeTimeNodeOverrideCleared e) => ApplyIfActive(e.ProfileId);
    private Task When(TuningProfileNaeTimeNodeLaneOverrideSet e) => ApplyIfActive(e.ProfileId);
    private Task When(TuningProfileNaeTimeNodeLaneOverrideCleared e) => ApplyIfActive(e.ProfileId);
    private Task When(TuningProfileImmersionRCLapRFLaneOverrideSet e) => ApplyIfActive(e.ProfileId);
    private Task When(TuningProfileImmersionRCLapRFLaneOverrideCleared e) => ApplyIfActive(e.ProfileId);
    private Task When(TuningProfileNaeTimeNodePilotOverrideSet e) => ApplyIfActive(e.ProfileId);
    private Task When(TuningProfileNaeTimeNodePilotOverrideCleared e) => ApplyIfActive(e.ProfileId);
    private Task When(TuningProfileImmersionRCLapRFPilotOverrideSet e) => ApplyIfActive(e.ProfileId);
    private Task When(TuningProfileImmersionRCLapRFPilotOverrideCleared e) => ApplyIfActive(e.ProfileId);
    private Task When(TuningProfileFPVGateLaneDefaultsSet e) => ApplyIfActive(e.ProfileId);
    private Task When(TuningProfileFPVGateLaneOverrideSet e) => ApplyIfActive(e.ProfileId);
    private Task When(TuningProfileFPVGateLaneOverrideCleared e) => ApplyIfActive(e.ProfileId);
    private Task When(TuningProfileFPVGatePilotOverrideSet e) => ApplyIfActive(e.ProfileId);
    private Task When(TuningProfileFPVGatePilotOverrideCleared e) => ApplyIfActive(e.ProfileId);

    // A different pilot on a lane, or different timers on the active session's track
    private Task When(OpenPracticeSessionActivated _) => ApplyActiveProfile();
    private Task When(OpenPracticeSessionDeactivated _) => ApplyActiveProfile();
    private Task When(OpenPracticeSessionTrackChanged _) => ApplyActiveProfile();
    private Task When(OpenPracticeSessionLanePilotSet _) => ApplyActiveProfile();
    private Task When(OpenPracticeSessionLanePilotReset _) => ApplyActiveProfile();
    private Task When(OpenPracticeSessionLanePilotSwapped _) => ApplyActiveProfile();
    private Task When(TrackDetectorAdded _) => ApplyActiveProfile();
    private Task When(TrackDetectorRemoved _) => ApplyActiveProfile();

    // New timers and lanes
    private Task When(NaeTimeNodeNetworkDeviceRegistered _) => ApplyActiveProfile();
    private Task When(NaeTimeNodeSerialEsp32NodeRegistered _) => ApplyActiveProfile();
    private Task When(NaeTimeNodeRFLaneCreated _) => ApplyActiveProfile();
    // A LapRF's lanes are created before the LapRF is registered, so it's tuned once it is
    private Task When(ImmersionRCLapRFNetworkDeviceRegistered _) => ApplyActiveProfile();
    private Task When(FPVGateNetworkDeviceRegistered _) => ApplyActiveProfile();
    private Task When(FPVGateLaneCreated _) => ApplyActiveProfile();

    private async Task ApplyIfActive(Guid profileId)
    {
        TuningProfile? profile = await _tuningQueryHandler.GetActiveProfile();
        if (profile?.Id == profileId)
        {
            await Apply(profile);
        }
    }

    private async Task ApplyActiveProfile()
    {
        TuningProfile? profile = await _tuningQueryHandler.GetActiveProfile();
        if (profile != null)
        {
            await Apply(profile);
        }
    }

    private async Task Apply(TuningProfile profile)
    {
        (HashSet<Guid> trackTimers, Dictionary<byte, Guid> lanePilots) = await GetActiveSessionPilots();

        Guid? PilotOn(Guid timerId, byte lane)
            => trackTimers.Contains(timerId) && lanePilots.TryGetValue(lane, out Guid pilotId) ? pilotId : null;

        foreach (NaeTimeNode node in await _hardwareQueryHandler.GetAllNaeTimeNodes())
        {
            await Try(node.Id, null, () => ApplyNaeTimeNode(node, profile.ResolveNaeTimeNode(node.Id).Value));

            foreach (NaeTimeNodeLane lane in node.Lanes)
            {
                await Try(node.Id, lane.LaneId, () => ApplyNaeTimeNodeLane(node.Id, lane, profile.ResolveNaeTimeNodeLane(node.Id, lane.LaneId, PilotOn(node.Id, lane.LaneId)).Value));
            }
        }

        foreach (ImmersionRCLapRF lapRF in await _hardwareQueryHandler.GetAllImmersionRCLapRFs())
        {
            foreach (ImmersionRCLapRFLane lane in lapRF.Lanes)
            {
                await Try(lapRF.Id, lane.LaneId, () => ApplyImmersionRCLapRFLane(lapRF.Id, lane, profile.ResolveImmersionRCLapRFLane(lapRF.Id, lane.LaneId, PilotOn(lapRF.Id, lane.LaneId)).Value));
            }
        }

        foreach (NetworkFPVGate gate in await _hardwareQueryHandler.GetAllFPVGates())
        {
            foreach (FPVGateLane lane in gate.Lanes)
            {
                await Try(gate.Id, lane.LaneId, () => ApplyFPVGateLane(gate.Id, lane, profile.ResolveFPVGateLane(gate.Id, lane.LaneId, PilotOn(gate.Id, lane.LaneId)).Value));
            }
        }
    }

    /// <summary>Tunes the rest of the timers even if one can't be.</summary>
    private async Task Try(Guid timerId, byte? lane, Func<Task> apply)
    {
        try
        {
            await apply();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Couldn't apply the tuning profile to timer {TimerId} lane {Lane}", timerId, lane);
        }
    }

    /// <returns>The timers on the active session's track, and the pilot flying each of its lanes.</returns>
    private async Task<(HashSet<Guid> TrackTimers, Dictionary<byte, Guid> LanePilots)> GetActiveSessionPilots()
    {
        Session? activeSession = await _sessionQueryHandler.GetActiveSession();
        if (activeSession is null || activeSession.Type != SessionType.OpenPractice)
        {
            return ([], []);
        }

        OpenPracticeSession? session = await _openPracticeQueryHandler.GetByIdAsync(activeSession.Id);
        Track? track = session is null ? null : await _trackQueryHandler.GetTrack(session.TrackId);
        if (session is null || track is null)
        {
            return ([], []);
        }

        Dictionary<byte, Guid> lanePilots = session.Lanes.Where(x => x.PilotId.HasValue).ToDictionary(x => x.Lane, x => x.PilotId!.Value);
        return (track.Detectors.Select(x => x.Id).ToHashSet(), lanePilots);
    }

    private async Task ApplyNaeTimeNode(NaeTimeNode node, NaeTimeNodeTuningSettings tuning)
    {
        if (tuning.AdcAttenuation is byte attenuation && node.AdcAttenuation.Requested != attenuation)
        {
            await _naeTimeNodeCommandHandler.RequestAdcAttenuation(node.Id, attenuation);
        }
    }

    // Everything that's changed on a lane is asked for at once
    private async Task ApplyNaeTimeNodeLane(Guid timerId, NaeTimeNodeLane lane, NaeTimeNodeLaneTuningSettings tuning)
    {
        NaeTimeNodeDetectionSettings detection = tuning.ToDetectionSettings();
        NodeLaneSettings settings = new(
            Detection: lane.Detection.Requested != detection ? ToCommand(detection) : null,
            EntryThreshold: tuning.EntryThreshold is ushort entry && lane.EntryThreshold.Requested != entry ? entry : null,
            ExitThreshold: tuning.ExitThreshold is ushort exit && lane.ExitThreshold.Requested != exit ? exit : null);

        if (settings != new NodeLaneSettings())
        {
            await _naeTimeNodeCommandHandler.RequestLaneSettings(timerId, lane.LaneId, settings);
        }
    }

    private async Task ApplyImmersionRCLapRFLane(Guid timerId, ImmersionRCLapRFLane lane, ImmersionRCLapRFLaneTuningSettings tuning)
    {
        LapRFLaneSettings settings = new(
            Gain: tuning.Gain is ushort gain && lane.Gain.Requested != gain ? gain : null,
            Threshold: tuning.Threshold is float threshold && lane.Threshold.Requested != threshold ? threshold : null);

        if (settings != new LapRFLaneSettings())
        {
            await _immersionRCLapRFCommandHandler.RequestLaneSettings(timerId, lane.LaneId, settings);
        }
    }

    private async Task ApplyFPVGateLane(Guid timerId, FPVGateLane lane, FPVGateLaneTuningSettings tuning)
    {
        GateLaneSettings settings = new(
            EntryThreshold: tuning.EntryThreshold is byte entry && lane.EntryThreshold.Requested != entry ? entry : null,
            ExitThreshold: tuning.ExitThreshold is byte exit && lane.ExitThreshold.Requested != exit ? exit : null);

        if (settings != new GateLaneSettings())
        {
            await _fpvGateCommandHandler.RequestLaneSettings(timerId, lane.LaneId, settings);
        }
    }

    private static NodeDetectionSettings ToCommand(NaeTimeNodeDetectionSettings settings)
        => new(settings.IsAutomatic, settings.EntryPercent, settings.ExitPercent, settings.AcceptPercent, settings.TimingPercent, settings.MinimumPeakHeight,
            settings.PoweredMargin, settings.FlyingMovement, settings.MergeMilliseconds);
}
