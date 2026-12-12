namespace NaeTime.Events.Integration;

// The frequency to tune a timer lane to, and the band it's from if it's one of a band's channels
public record TimerLaneFrequencyChange(byte? BandId, int FrequencyInMHz);
public record NaeTimeNodeLaneDetectionChange(bool IsAutomatic, byte EntryPercent, byte ExitPercent, byte AcceptPercent, byte TimingPercent, ushort MinimumPeakHeight, ushort PoweredMargin, ushort FlyingMovement, ushort MergeMilliseconds);

// The settings to set on a node lane, all at once; null values are left as they are. Pass colours are 0xRRGGBB, 0 for no flash.
public record NaeTimeNodeLaneSettingsChangeRequested(Guid TimerId, byte Lane, bool? IsEnabled, TimerLaneFrequencyChange? Frequency, ushort? EntryThreshold, ushort? ExitThreshold, uint? PassColour, NaeTimeNodeLaneDetectionChange? Detection);
public record NaeTimeNodeLaneConfigurationResyncRequested(Guid TimerId);
public record NaeTimeNodeLaneDetectionResetRequested(Guid TimerId, byte Lane);

public record NaeTimeNodeLaneConfigured(Guid TimerId, byte Lane, bool IsEnabled, byte? BandId, int FrequencyInMHz, ushort EntryThreshold, ushort ExitThreshold);

public record NaeTimeNodeAdcAttenuationChangeRequested(Guid TimerId, byte Attenuation);
