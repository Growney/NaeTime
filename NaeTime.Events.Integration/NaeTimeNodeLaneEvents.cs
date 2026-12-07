namespace NaeTime.Events.Integration;

public record NaeTimeNodeLaneStatusChangeRequested(Guid TimerId, byte Lane, bool IsEnabled);
public record NaeTimeNodeLaneFrequencyChangeRequested(Guid TimerId, byte Lane, byte? BandId, int FrequencyInMHz);
public record NaeTimeNodeLaneEntryThresholdChangeRequested(Guid TimerId, byte Lane, ushort Threshold);
public record NaeTimeNodeLaneExitThresholdChangeRequested(Guid TimerId, byte Lane, ushort Threshold);
public record NaeTimeNodeLanePassColourChangeRequested(Guid TimerId, byte Lane, uint Colour);
public record NaeTimeNodeLaneConfigurationResyncRequested(Guid TimerId);

public record NaeTimeNodeLaneConfigured(Guid TimerId, byte Lane, bool IsEnabled, byte? BandId, int FrequencyInMHz, ushort EntryThreshold, ushort ExitThreshold);

public record NaeTimeNodeAdcAttenuationChangeRequested(Guid TimerId, byte Attenuation);
