namespace NaeTime.Events.Integration;

// The settings to set on an FPVGate lane, all at once; null values are left as they are. Thresholds are the gate's 0-255 levels.
public record FPVGateLaneSettingsChangeRequested(Guid TimerId, byte Lane, bool? IsEnabled, TimerLaneFrequencyChange? Frequency, byte? EntryThreshold, byte? ExitThreshold);
public record FPVGateLaneConfigurationResyncRequested(Guid TimerId);

public record FPVGateLaneConfigured(Guid TimerId, byte Lane, bool IsEnabled, byte? BandId, int FrequencyInMHz, byte EntryThreshold, byte ExitThreshold);
