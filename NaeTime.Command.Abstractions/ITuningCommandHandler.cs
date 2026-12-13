namespace NaeTime.Command.Abstractions;

/// <summary>
/// Tuning profiles: named sets of timer tuning (e.g. indoors and outdoors), one of which is active and applied to the timers.
/// Setting an override with nothing set clears it.
/// </summary>
public interface ITuningCommandHandler
{
    Task CreateProfile(Guid id, string name);
    /// <summary>Creates a profile with everything set in <paramref name="sourceId"/>.</summary>
    Task CopyProfile(Guid sourceId, Guid id, string name);
    Task RenameProfile(Guid id, string name);
    /// <summary>Deletes a profile. The active profile can't be deleted.</summary>
    Task DeleteProfile(Guid id);
    /// <summary>Makes <paramref name="id"/> the active profile, which is then applied to every timer.</summary>
    Task ActivateProfile(Guid id);
    /// <summary>Stops applying a profile. The timers keep the tuning they have.</summary>
    Task DeactivateProfile();

    Task SetNaeTimeNodeDefaults(Guid profileId, NodeTuning tuning);
    Task SetNaeTimeNodeLaneDefaults(Guid profileId, NodeLaneTuning tuning);
    Task SetImmersionRCLapRFLaneDefaults(Guid profileId, LapRFLaneTuning tuning);

    Task SetNaeTimeNodeOverride(Guid profileId, Guid timerId, NodeTuning tuning);
    Task ClearNaeTimeNodeOverride(Guid profileId, Guid timerId);
    Task SetNaeTimeNodeLaneOverride(Guid profileId, Guid timerId, byte lane, NodeLaneTuning tuning);
    Task ClearNaeTimeNodeLaneOverride(Guid profileId, Guid timerId, byte lane);
    Task SetImmersionRCLapRFLaneOverride(Guid profileId, Guid timerId, byte lane, LapRFLaneTuning tuning);
    Task ClearImmersionRCLapRFLaneOverride(Guid profileId, Guid timerId, byte lane);

    Task SetNaeTimeNodePilotOverride(Guid profileId, Guid pilotId, NodeLaneTuning tuning);
    Task ClearNaeTimeNodePilotOverride(Guid profileId, Guid pilotId);
    Task SetImmersionRCLapRFPilotOverride(Guid profileId, Guid pilotId, LapRFLaneTuning tuning);
    Task ClearImmersionRCLapRFPilotOverride(Guid profileId, Guid pilotId);

    Task SetFPVGateLaneDefaults(Guid profileId, GateLaneTuning tuning);
    Task SetFPVGateLaneOverride(Guid profileId, Guid timerId, byte lane, GateLaneTuning tuning);
    Task ClearFPVGateLaneOverride(Guid profileId, Guid timerId, byte lane);
    Task SetFPVGatePilotOverride(Guid profileId, Guid pilotId, GateLaneTuning tuning);
    Task ClearFPVGatePilotOverride(Guid profileId, Guid pilotId);
}
