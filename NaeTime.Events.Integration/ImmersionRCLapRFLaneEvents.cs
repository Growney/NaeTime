namespace NaeTime.Events.Integration;

// The settings to set on a LapRF lane, all at once; null values are left as they are
public record ImmersionRCLapRFLaneSettingsChangeRequested(Guid TimerId, byte Lane, bool? IsEnabled, TimerLaneFrequencyChange? Frequency, ushort? Gain, float? Threshold);
public record ImmersionRCLapRFLaneConfigurationResyncRequested(Guid TimerId);

public record ImmersionRCLapRFLaneConfigured(Guid TimerId, byte Lane, bool IsEnabled, byte? BandId, int FrequencyInMHz, float Threshold, ushort Gain);
