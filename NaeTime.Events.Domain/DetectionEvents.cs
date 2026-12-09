namespace NaeTime.Events.Domain;

/// <summary>A timer detected a pass.</summary>
/// <param name="HardwareTime">The timer's own clock (microseconds) at the pass.</param>
/// <param name="ClockEpoch">
/// The run of the timer's clock <paramref name="HardwareTime"/> is from (a new one each time the timer restarts). Laps between two of
/// the timer's detections are timed by their hardware times only when both are from the same run. Null when it isn't known.
/// </param>
/// <param name="UtcTime">When the pass happened on the server's reference clock: the hardware time mapped onto it, or when the pass was received if the timer's clock wasn't synchronised.</param>
/// <param name="TimeUncertainty">How far out <paramref name="UtcTime"/> could be; null when the timer's clock wasn't synchronised.</param>
public record HardwareDetectionOccured(Guid Id, Guid TimerId, byte Lane, ulong HardwareTime, uint? ClockEpoch, DateTime UtcTime, TimeSpan? TimeUncertainty);

/// <param name="UtcTime">When the detection happened on the server's reference clock.</param>
/// <param name="HardwareTime">
/// The timer's own clock (microseconds) at the detection, when it was placed against the timer's clock (such as when reviewing its
/// RSSI by hardware time), so its laps are timed against the timer's other detections on that clock. Null for most manual detections.
/// </param>
/// <param name="ClockEpoch">The run of the timer's clock <paramref name="HardwareTime"/> is from.</param>
public record DetectionManuallyTriggered(Guid Id, Guid TimerId, byte Lane, DateTime UtcTime, ulong? HardwareTime = null, uint? ClockEpoch = null);

public record DetectionSessionOverridden(Guid Id, Guid SessionId);
public record DetectionPilotOverridden(Guid Id, Guid PilotId);
public record DetectionStatusSet(Guid Id, bool IsValid);
/// <summary>A manual detection was moved to another time. Any hardware time it had no longer applies.</summary>
public record DetectionMoved(Guid Id, DateTime UtcTime);
