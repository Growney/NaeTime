namespace NaeTime.Events.Domain;

// How the timers are tuned, kept as named profiles (e.g. indoors and outdoors) of which one is active.
// A null value isn't set at that level, so the level below it applies: pilot, then timer or timer lane, then the profile's
// defaults, then the built-in defaults.

/// <summary>Pass detection on a NaeTime node lane; see NodeDetectionSettings for what each value means.</summary>
public record NaeTimeNodeLaneTuning(bool? IsAutomatic, byte? EntryPercent, byte? ExitPercent, byte? AcceptPercent, byte? TimingPercent, ushort? MinimumPeakHeight, ushort? PoweredMargin, ushort? FlyingMovement, ushort? MergeMilliseconds, ushort? EntryThreshold, ushort? ExitThreshold);
public record ImmersionRCLapRFLaneTuning(ushort? Gain, float? Threshold);
/// <summary>An FPVGate lane's Enter At and Exit At levels (0-255).</summary>
public record FPVGateLaneTuning(byte? EntryThreshold, byte? ExitThreshold);
/// <summary>Settings for a whole NaeTime node.</summary>
public record NaeTimeNodeTuning(byte? AdcAttenuation);

// TuningProfile aggregate, one stream per profile
public record TuningProfileCreated(Guid ProfileId, string Name);
public record TuningProfileRenamed(Guid ProfileId, string Name);
public record TuningProfileDeleted(Guid ProfileId);

public record TuningProfileNaeTimeNodeDefaultsSet(Guid ProfileId, NaeTimeNodeTuning Tuning);
public record TuningProfileNaeTimeNodeLaneDefaultsSet(Guid ProfileId, NaeTimeNodeLaneTuning Tuning);
public record TuningProfileImmersionRCLapRFLaneDefaultsSet(Guid ProfileId, ImmersionRCLapRFLaneTuning Tuning);

public record TuningProfileNaeTimeNodeOverrideSet(Guid ProfileId, Guid TimerId, NaeTimeNodeTuning Tuning);
public record TuningProfileNaeTimeNodeOverrideCleared(Guid ProfileId, Guid TimerId);
public record TuningProfileNaeTimeNodeLaneOverrideSet(Guid ProfileId, Guid TimerId, byte Lane, NaeTimeNodeLaneTuning Tuning);
public record TuningProfileNaeTimeNodeLaneOverrideCleared(Guid ProfileId, Guid TimerId, byte Lane);
public record TuningProfileImmersionRCLapRFLaneOverrideSet(Guid ProfileId, Guid TimerId, byte Lane, ImmersionRCLapRFLaneTuning Tuning);
public record TuningProfileImmersionRCLapRFLaneOverrideCleared(Guid ProfileId, Guid TimerId, byte Lane);

public record TuningProfileNaeTimeNodePilotOverrideSet(Guid ProfileId, Guid PilotId, NaeTimeNodeLaneTuning Tuning);
public record TuningProfileNaeTimeNodePilotOverrideCleared(Guid ProfileId, Guid PilotId);
public record TuningProfileImmersionRCLapRFPilotOverrideSet(Guid ProfileId, Guid PilotId, ImmersionRCLapRFLaneTuning Tuning);
public record TuningProfileImmersionRCLapRFPilotOverrideCleared(Guid ProfileId, Guid PilotId);

public record TuningProfileFPVGateLaneDefaultsSet(Guid ProfileId, FPVGateLaneTuning Tuning);
public record TuningProfileFPVGateLaneOverrideSet(Guid ProfileId, Guid TimerId, byte Lane, FPVGateLaneTuning Tuning);
public record TuningProfileFPVGateLaneOverrideCleared(Guid ProfileId, Guid TimerId, byte Lane);
public record TuningProfileFPVGatePilotOverrideSet(Guid ProfileId, Guid PilotId, FPVGateLaneTuning Tuning);
public record TuningProfileFPVGatePilotOverrideCleared(Guid ProfileId, Guid PilotId);

// ActiveTuningProfile aggregate, a single stream like ActiveSession
public record TuningProfileActivated(Guid ProfileId);
public record TuningProfileDeactivated(Guid ProfileId);
