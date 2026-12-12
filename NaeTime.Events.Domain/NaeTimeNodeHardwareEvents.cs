namespace NaeTime.Events.Domain;

public record NaeTimeNodeSerialEsp32NodeRegistered(Guid TimerId, string Name, string Port, byte Lanes);
public record NaeTimeNodeSerialEsp32NodeConfigurationChanged(Guid TimerId, string Port);

public record NaeTimeNodeNetworkDeviceRegistered(Guid TimerId, string Name, string Host, ushort Port, byte Lanes);
public record NaeTimeNodeNetworkConfigurationChanged(Guid TimerId, string Host, ushort Port);
public record NaeTimeNodeRFLaneCreated(Guid TimerId, byte LaneId);
// The node reported a different number of lanes (its RX5808 modules can be shared between lanes)
public record NaeTimeNodeLaneCountChanged(Guid TimerId, byte Lanes);

public record NaeTimeNodeRenamed(Guid TimerId, string Name);

public record NaeTimeNodeSerialEsp32ConfigurationChanged(Guid TimerId, string Port);

public record NaeTimeNodeTimerConnected(Guid TimerId);
public record NaeTimeNodeTimerDisconnected(Guid TimerId);
public record NaeTimeNodeConfigurationUnconfirmed(Guid TimerId, byte Lanes);

// How the node finds passes on a lane; see NodeDetectionSettings in NaeTime.Command.Abstractions for what each value means
public record NaeTimeNodeLaneDetectionSettings(bool IsAutomatic, byte EntryPercent, byte ExitPercent, byte AcceptPercent, byte TimingPercent, ushort MinimumPeakHeight, ushort PoweredMargin, ushort FlyingMovement, ushort MergeMilliseconds);

// Everything that's set on a node lane. Asked for: null hasn't been asked for. Confirmed: null isn't known.
// Pass colours are 0xRRGGBB; 0 means the lane does not flash on a pass.
public record NaeTimeNodeLaneSettings(bool? IsEnabled, TimerLaneFrequency? Frequency, ushort? EntryThreshold, ushort? ExitThreshold, uint? PassColour, NaeTimeNodeLaneDetectionSettings? Detection);
// Everything the lane is asked to have, what's just been asked for along with what was asked for before
public record NaeTimeNodeLaneSettingsRequested(Guid TimerId, byte Lane, NaeTimeNodeLaneSettings Settings);
// Everything the node has confirmed the lane has, what it's just confirmed along with what it confirmed before
public record NaeTimeNodeLaneSettingsConfirmed(Guid TimerId, byte Lane, NaeTimeNodeLaneSettings Settings);
// The node confirmed settings other than the ones asked for; Desired and Actual are everything asked for and everything confirmed
public record NaeTimeNodeLaneSettingsMismatch(Guid TimerId, byte Lane, NaeTimeNodeLaneSettings Desired, NaeTimeNodeLaneSettings Actual);
// Only the settings that couldn't be set
public record NaeTimeNodeLaneSettingsConfigurationFailed(Guid TimerId, byte Lane, NaeTimeNodeLaneSettings Settings, string Reason);

// The node is asked to forget what it learned about the lane (empty channel level, floor, typical pass height)
public record NaeTimeNodeLaneLearningResetRequested(Guid TimerId, byte Lane);

// ADC attenuation applies to every lane's RSSI ADC: 0 = 0dB, 1 = 2.5dB, 2 = 6dB, 3 = 11dB
public record NaeTimeNodeAdcAttenuationRequested(Guid TimerId, byte Attenuation);
public record NaeTimeNodeAdcAttenuationConfigured(Guid TimerId, byte Attenuation);
public record NaeTimeNodeAdcAttenuationMismatch(Guid TimerId, byte DesiredAttenuation, byte ActualAttenuation);
public record NaeTimeNodeAdcAttenuationConfigurationFailed(Guid TimerId, byte Attenuation, string Reason);
