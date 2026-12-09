namespace NaeTime.Events.Domain;
public record HardwareDetectionOccured(Guid Id, Guid TimerId, byte Lane, ulong? HardwareTime, long SoftwareTime, DateTime UtcTime);
/// <param name="HardwareTime">
/// The timer's own clock (microseconds) at the detection, when it was placed against the timer's clock (such as when reviewing its
/// RSSI by hardware time), so its laps are timed against the timer's other detections on that clock. Null for most manual detections.
/// </param>
public record DetectionManuallyTriggered(Guid Id, Guid TimerId, byte Lane, long SoftwareTime, DateTime UtcTime, ulong? HardwareTime = null);

public record DetectionSessionOverridden(Guid Id, Guid SessionId);
public record DetectionPilotOverridden(Guid Id, Guid PilotId);
public record DetectionStatusSet(Guid Id, bool IsValid);
public record DetectionMoved(Guid Id, long SoftwareTime, DateTime UtcTime);