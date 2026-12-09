namespace NaeTime.Command.Abstractions;

public interface IDetectionCommandHandler
{
    /// <summary>A timer detected a pass.</summary>
    /// <param name="hardwareTime">The timer's own clock (microseconds) at the pass.</param>
    /// <param name="clockEpoch">The run of the timer's clock the hardware time is from, if known.</param>
    /// <param name="utcTime">When the pass happened on the reference clock (the hardware time mapped onto it), or when it was received if the timer's clock isn't synchronised.</param>
    /// <param name="timeUncertainty">How far out <paramref name="utcTime"/> could be; null when the timer's clock isn't synchronised.</param>
    Task Trigger(Guid id, Guid timerId, byte laneId, ulong hardwareTime, uint? clockEpoch, DateTime utcTime, TimeSpan? timeUncertainty);
    /// <summary>A detection triggered by hand now.</summary>
    Task Trigger(Guid id, Guid timerId, byte laneId);
    Task OverrideSession(Guid detectionId, Guid sessionId);
    Task OverridePilot(Guid detectionId, Guid pilotId);
    Task SetStatus(Guid detectionId, bool isValid);
    Task Move(Guid detectionId, DateTime utcTime);
}
