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

public record NaeTimeNodeLaneEnableRequested(Guid TimerId, byte Lane);
public record NaeTimeNodeLaneDisableRequested(Guid TimerId, byte Lane);
public record NaeTimeNodeLaneEnabled(Guid TimerId, byte Lane);
public record NaeTimeNodeLaneDisabled(Guid TimerId, byte Lane);
public record NaeTimeNodeLaneStatusMismatch(Guid TimerId, byte Lane, bool DesiredStatus, bool ActualStatus);
public record NaeTimeNodeRFLaneStatusConfigurationFailed(Guid TimerId, byte Lane, bool DesiredStatus, string Reason);

public record NaeTimeNodeLaneFrequencyRequested(Guid TimerId, byte Lane, byte? BandId, int FrequencyInMHz);
public record NaeTimeNodeLaneFrequencyTuned(Guid TimerId, byte Lane, byte? BandId, int FrequencyInMHz);
public record NaeTimeNodeLaneFrequencyMismatch(Guid TimerId, byte Lane, byte? DesiredBandId, int DesiredFrequencyInMHz, byte? ActualBandId, int ActualFrequencyInMHz);
public record NaeTimeNodeLaneFrequencyTuningFailed(Guid TimerId, byte Lane, byte? BandId, int FrequencyInMHz, string Reason);

public record NaeTimeNodeLaneEntryThresholdRequested(Guid TimerId, byte Lane, ushort Threshold);
public record NaeTimeNodeLaneEntryThresholdConfigured(Guid TimerId, byte Lane, ushort Threshold);
public record NaeTimeNodeLaneExitThresholdMismatch(Guid TimerId, byte Lane, ushort DesiredThreshold, ushort ActualThreshold);
public record NaeTimeNodeLaneExitThresholdConfigurationFailed(Guid TimerId, byte Lane, ushort Threshold, string Reason);

public record NaeTimeNodeLaneExitThresholdRequested(Guid TimerId, byte Lane, ushort Threshold);
public record NaeTimeNodeLaneExitThresholdConfigured(Guid TimerId, byte Lane, ushort Threshold);
public record NaeTimeNodeLaneEntryThresholdMismatch(Guid TimerId, byte Lane, ushort DesiredThreshold, ushort ActualThreshold);
public record NaeTimeNodeLaneEntryThresholdConfigurationFailed(Guid TimerId, byte Lane, ushort Threshold, string Reason);

public record NaeTimeNodeTimerConnected(Guid TimerId);
public record NaeTimeNodeTimerDisconnected(Guid TimerId);
public record NaeTimeNodeConfigurationUnconfirmed(Guid TimerId, byte Lanes);
public record NaeTimeNodeLaneConfigurationUnconfirmed(Guid TimerId, byte Lane);
// Pass colours are 0xRRGGBB; 0 means the lane does not flash on a pass
public record NaeTimeNodeLanePassColourRequested(Guid TimerId, byte Lane, uint Colour);
public record NaeTimeNodeLanePassColourConfigured(Guid TimerId, byte Lane, uint Colour);
public record NaeTimeNodeLanePassColourMismatch(Guid TimerId, byte Lane, uint DesiredColour, uint ActualColour);
public record NaeTimeNodeLanePassColourConfigurationFailed(Guid TimerId, byte Lane, uint Colour, string Reason);

// How the node finds passes on a lane; see NodeDetectionSettings in NaeTime.Command.Abstractions for what each value means
public record NaeTimeNodeLaneDetectionSettings(bool IsAutomatic, byte EntryPercent, byte ExitPercent, byte AcceptPercent, byte TimingPercent, ushort MinimumPeakHeight, ushort PoweredMargin, ushort FlyingMovement, ushort MergeMilliseconds);
public record NaeTimeNodeLaneDetectionRequested(Guid TimerId, byte Lane, NaeTimeNodeLaneDetectionSettings Settings);
public record NaeTimeNodeLaneDetectionConfigured(Guid TimerId, byte Lane, NaeTimeNodeLaneDetectionSettings Settings);
public record NaeTimeNodeLaneDetectionMismatch(Guid TimerId, byte Lane, NaeTimeNodeLaneDetectionSettings Desired, NaeTimeNodeLaneDetectionSettings Actual);
public record NaeTimeNodeLaneDetectionConfigurationFailed(Guid TimerId, byte Lane, NaeTimeNodeLaneDetectionSettings Settings, string Reason);
// The node is asked to forget what it learned about the lane (empty channel level, floor, typical pass height)
public record NaeTimeNodeLaneLearningResetRequested(Guid TimerId, byte Lane);

// ADC attenuation applies to every lane's RSSI ADC: 0 = 0dB, 1 = 2.5dB, 2 = 6dB, 3 = 11dB
public record NaeTimeNodeAdcAttenuationRequested(Guid TimerId, byte Attenuation);
public record NaeTimeNodeAdcAttenuationConfigured(Guid TimerId, byte Attenuation);
public record NaeTimeNodeAdcAttenuationMismatch(Guid TimerId, byte DesiredAttenuation, byte ActualAttenuation);
public record NaeTimeNodeAdcAttenuationConfigurationFailed(Guid TimerId, byte Attenuation, string Reason);
