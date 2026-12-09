namespace NaeTime.Events.Integration;

public record NaeTimeNodeLaneStatusChangeRequested(Guid TimerId, byte Lane, bool IsEnabled);
public record NaeTimeNodeLaneFrequencyChangeRequested(Guid TimerId, byte Lane, byte? BandId, int FrequencyInMHz);
public record NaeTimeNodeLaneEntryThresholdChangeRequested(Guid TimerId, byte Lane, ushort Threshold);
public record NaeTimeNodeLaneExitThresholdChangeRequested(Guid TimerId, byte Lane, ushort Threshold);
public record NaeTimeNodeLanePassColourChangeRequested(Guid TimerId, byte Lane, uint Colour);
public record NaeTimeNodeLaneConfigurationResyncRequested(Guid TimerId);
public record NaeTimeNodeLaneDetectionChangeRequested(Guid TimerId, byte Lane, bool IsAutomatic, byte EntryPercent, byte ExitPercent, byte AcceptPercent, byte TimingPercent, ushort MinimumPeakHeight, ushort PoweredMargin, ushort FlyingMovement, ushort MergeMilliseconds);
public record NaeTimeNodeLaneDetectionResetRequested(Guid TimerId, byte Lane);

public record NaeTimeNodeLaneConfigured(Guid TimerId, byte Lane, bool IsEnabled, byte? BandId, int FrequencyInMHz, ushort EntryThreshold, ushort ExitThreshold);

public record NaeTimeNodeAdcAttenuationChangeRequested(Guid TimerId, byte Attenuation);
