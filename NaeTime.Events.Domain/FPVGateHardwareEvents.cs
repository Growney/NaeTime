namespace NaeTime.Events.Domain;

// An FPVGate (https://github.com/LouisHitchcock/FPVGate), timed through the RotorHazard interface in its firmware. Each of the gate's
// receiver nodes is a lane: one on the RX5808 gate, eight on the ESP32-C5 multi-pilot gate.

/// <param name="Host">IP address or domain name of the gate (it calls itself fpvgate.local).</param>
public record FPVGateNetworkDeviceRegistered(Guid TimerId, string Name, string Host, ushort Port, byte Lanes);
public record FPVGateNetworkConfigurationChanged(Guid TimerId, string Host, ushort Port);
public record FPVGateLaneCreated(Guid TimerId, byte LaneId);
// The gate reported a different number of nodes (e.g. its firmware was changed between the RX5808 and the multi-pilot build)
public record FPVGateLaneCountChanged(Guid TimerId, byte Lanes);

public record FPVGateRenamed(Guid TimerId, string Name);

public record FPVGateTimerConnected(Guid TimerId);
public record FPVGateTimerDisconnected(Guid TimerId);
public record FPVGateConfigurationUnconfirmed(Guid TimerId, byte Lanes);

// Everything that's set on an FPVGate lane. Asked for: null hasn't been asked for. Confirmed: null isn't known.
// The thresholds are the gate's Enter At and Exit At levels, on its 0-255 RSSI scale.
public record FPVGateLaneSettings(bool? IsEnabled, TimerLaneFrequency? Frequency, byte? EntryThreshold, byte? ExitThreshold);
// Everything the lane is asked to have, what's just been asked for along with what was asked for before
public record FPVGateLaneSettingsRequested(Guid TimerId, byte Lane, FPVGateLaneSettings Settings);
// Everything the gate has confirmed the lane has, what it's just confirmed along with what it confirmed before
public record FPVGateLaneSettingsConfirmed(Guid TimerId, byte Lane, FPVGateLaneSettings Settings);
// The gate confirmed settings other than the ones asked for; Desired and Actual are everything asked for and everything confirmed
public record FPVGateLaneSettingsMismatch(Guid TimerId, byte Lane, FPVGateLaneSettings Desired, FPVGateLaneSettings Actual);
// Only the settings that couldn't be set
public record FPVGateLaneSettingsConfigurationFailed(Guid TimerId, byte Lane, FPVGateLaneSettings Settings, string Reason);
