namespace NaeTime.Events.Domain;

public record ImmersionRCLapRFNetworkDeviceRegistered(Guid TimerId, string Name, string IPAddress, ushort Port, byte Lanes);
public record ImmersionRCLapRFNetworkConfigurationChanged(Guid TimerId, string IPAddress, ushort Port);
public record ImmersionRCLapRFLaneCreated(Guid TimerId, byte LaneId);

public record ImmersionRCLapRFRenamed(Guid TimerId, string Name);

// Everything that's set on a LapRF lane. Asked for: null hasn't been asked for. Confirmed: null isn't known.
public record ImmersionRCLapRFLaneSettings(bool? IsEnabled, TimerLaneFrequency? Frequency, ushort? Gain, float? Threshold);
// Everything the lane is asked to have, what's just been asked for along with what was asked for before
public record ImmersionRCLapRFLaneSettingsRequested(Guid TimerId, byte Lane, ImmersionRCLapRFLaneSettings Settings);
// Everything the LapRF has confirmed the lane has, what it's just confirmed along with what it confirmed before
public record ImmersionRCLapRFLaneSettingsConfirmed(Guid TimerId, byte Lane, ImmersionRCLapRFLaneSettings Settings);
// The LapRF confirmed settings other than the ones asked for; Desired and Actual are everything asked for and everything confirmed
public record ImmersionRCLapRFLaneSettingsMismatch(Guid TimerId, byte Lane, ImmersionRCLapRFLaneSettings Desired, ImmersionRCLapRFLaneSettings Actual);
// Only the settings that couldn't be set
public record ImmersionRCLapRFLaneSettingsConfigurationFailed(Guid TimerId, byte Lane, ImmersionRCLapRFLaneSettings Settings, string Reason);

public record ImmersionRCLapRFTimerConnected(Guid TimerId);
public record ImmersionRCLapRFTimerDisconnected(Guid TimerId);
public record ImmersionRCLapRFConfigurationUnconfirmed(Guid TimerId, byte Lanes);