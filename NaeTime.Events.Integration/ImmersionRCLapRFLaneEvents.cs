namespace NaeTime.Events.Integration;

public record ImmersionRCLapRFLaneStatusChangeRequested(Guid TimerId, byte Lane, bool IsEnabled);
public record ImmersionRCLapRFLaneFrequencyChangeRequested(Guid TimerId, byte Lane, byte? BandId, int FrequencyInMHz);
public record ImmersionRCLapRFLaneThresholdChangeRequested(Guid TimerId, byte Lane, float Threshold);
public record ImmersionRCLapRFLaneGainChangeRequested(Guid TimerId, byte Lane, ushort Gain);
public record ImmersionRCLapRFLaneConfigurationResyncRequested(Guid TimerId);

public record ImmersionRCLapRFLaneConfigured(Guid TimerId, byte Lane, bool IsEnabled, byte? BandId, int FrequencyInMHz, float Threshold, ushort Gain);
